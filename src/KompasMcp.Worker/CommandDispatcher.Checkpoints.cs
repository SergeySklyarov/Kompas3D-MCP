using System.Text;
using System.Text.Json.Nodes;
using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Files;
using KompasMcp.Domain.Paths;
using KompasMcp.Domain.Schema;

namespace KompasMcp.Worker;

/// <summary>File checkpoints of a part, a drawing or an assembly: create, restore and drop outside any
/// scenario.</summary>
/// <remarks>INVARIANT: the point is a copy of the document FILE, never a <c>SaveAs</c> of the live document —
/// <c>SaveAs</c> moves the document into the copy (MEASURED), so the client's next ordinary save would write
/// over the point. INVARIANT: nothing is written before the file plan and the checks pass, and the manifest is
/// written LAST. INVARIANT: an assembly point copies its whole graph and the copies keep their links to the
/// client's files, because a restore writes them back to those very paths — reassigning the links would make
/// the restored assembly point into the point folder. History: docs/decisions/files.md#checkpoint-tool</remarks>
public sealed partial class CommandDispatcher
{
    private readonly CheckpointStore _checkpoints;

    /// <summary>Root policy applied to a path read from a manifest before writing it back.</summary>
    /// <remarks>INVARIANT: a manifest is DATA, not a licence: the recorded path is judged by the same
    /// writable-root policy as a client path, and the copy is taken from inside the point folder only.
    /// History: docs/decisions/files.md#checkpoint-store</remarks>
    private readonly PathPolicy _restorePolicy;

    private object? Checkpoint(IpcFrame request)
    {
        var command = Argument<CheckpointCommand>(request);
        return command.Action switch
        {
            "create" => CheckpointCreate(command),
            "restore" => CheckpointRestore(command),
            "drop" => CheckpointDrop(command),
            _ => throw UnknownCheckpointAction(command.Action),
        };
    }

    /// <summary>Refusal for an unknown checkpoint action; the action names a destructive operation.</summary>
    /// <remarks>INVARIANT: this is one of the eleven dangerous dictionaries, so no value hint is published.
    /// History: docs/decisions/contracts.md#did-you-mean</remarks>
    internal static KompasContractException UnknownCheckpointAction(string? action) => new(
        ErrorCodes.InvalidArgument,
        $"Неизвестное действие контрольной точки: {action}. Допустимо: create, restore, drop.",
        RetryPolicy.Never,
        details: new Dictionary<string, object?>
        {
            ["field"] = "action",
            ["allowed"] = new[] { "create", "restore", "drop" },
        });

    // ---------------------------------------------------------------------------------------------
    // create
    // ---------------------------------------------------------------------------------------------

    private object? CheckpointCreate(CheckpointCommand command)
    {
        RejectForeign(command, "create");
        var documentId = RequireField(command.DocumentId, "document_id");

        if (command.Label is { Length: > 64 })
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "label длиннее 64 символов: метка хранится в манифесте точки и не обрезается молча.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "label", ["max_length"] = 64 });
        }

        var document = _session.RequireDocument(documentId);
        var context = _session.Context(document, includeTopology: false);

        // The field belongs to an assembly only; the refusal comes BEFORE the graph read and the copy.
        var externalParts = CheckpointExternalParts(command, document.Kind);

        // The graph is read before the plan: an assembly whose structure was not read has no file plan, and a
        // point of the top file alone would promise a graph it does not hold.
        var graph = document.Kind == DocumentKind.Assembly
            ? ReadComponentGraph(document)
            : Array.Empty<AssemblyComponentLink>();

        // The KIND decides the file plan, and the plan decides everything else: a refusal here writes nothing.
        var plan = CheckpointPlan.Files(document.Kind, context.Path, graph, externalParts);
        if (plan.Code is not null)
        {
            throw new KompasContractException(
                plan.Code,
                plan.Message,
                plan.Code == ErrorCodes.CheckpointNoFile ? RetryPolicy.SameOperationId : RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["kind"] = KindName(document.Kind),
                });
        }

        var path = context.Path!;

        // INVARIANT: every planned file is on disk BEFORE the first write, so a missing component is a
        // refusal and not a point that holds part of the graph.
        var missing = plan.Files
            .Where(file => !File.Exists(file.Path))
            .Select(file => file.Path)
            .ToArray();
        if (missing.Length > 0)
        {
            throw new KompasContractException(
                ErrorCodes.CheckpointNoFile,
                (missing.Length == 1
                    ? $"Файла '{missing[0]}' на диске нет"
                    : $"Файлов на диске нет ({missing.Length}): {string.Join(", ", missing.Take(5))}")
                + ": копировать нечего. Контрольная точка копирует ФАЙЛЫ, а не модель в памяти; сохраните "
                + "документы и повторите.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["path"] = path,
                    ["missing_files"] = missing,
                });
        }

        var dirtyBefore = context.Dirty;

        // A component's unsaved edit is absent from its FILE, so the point would hold the older file. The
        // point is still taken — the top document's own state is what CHECKPOINT_NEEDS_SAVE guards — but the
        // answer NAMES the components it did not capture, instead of letting the point claim their state.
        var dirtyComponents = _session.Documents
            .Where(open => open.Path is string openPath && openPath.Length > 0
                && !string.Equals(openPath, path, StringComparison.OrdinalIgnoreCase)
                && plan.Files.Any(file => string.Equals(file.Path, openPath, StringComparison.OrdinalIgnoreCase)))
            .Where(_session.IsDirty)
            .Select(open => open.Path!)
            .ToArray();

        var saved = false;
        if (dirtyBefore && command.SaveFirst != true)
        {
            throw new KompasContractException(
                ErrorCodes.CheckpointNeedsSave,
                "В документе есть несохранённые изменения: копия снимется с ФАЙЛА и содержала бы прежнее "
                + "состояние, а не то, что видит клиент. Сохраните документ (save_first=true) и повторите.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["dirty_state"] = "dirty",
                    ["save_first_required"] = true,
                });
        }

        if (dirtyBefore)
        {
            // A refused save is a refused point: nothing has been copied yet, and the save's own code says why.
            _session.SaveDocument(document, targetPath: null);
            saved = true;
            context = _session.Context(document, includeTopology: false);
        }

        var listing = _checkpoints.List(path);
        if (listing.LimitReached)
        {
            throw new KompasContractException(
                ErrorCodes.CheckpointLimit,
                $"У документа уже {CheckpointStore.Limit} контрольных точек (предел): новую не снимаю. "
                + "Удалите ненужную явно (action=drop) и повторите.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["path"] = path,
                    ["limit"] = CheckpointStore.Limit,
                    ["checkpoint_ids"] = listing.Points.Select(point => point.CheckpointId).ToArray(),
                    ["unreadable"] = listing.Unreadable.Select(entry => entry.CheckpointId).ToArray(),
                });
        }

        // ---- Everything above changed nothing; the first write is the point folder below. ----
        var at = DateTimeOffset.UtcNow;
        var checkpointId = CheckpointStore.NewId(at, command.OperationId);
        var folder = _checkpoints.PointFolder(path, checkpointId);
        var files = new List<CheckpointFile>();
        CheckpointManifest? manifest = null;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var planned in plan.Files)
            {
                var copy = Path.Combine(folder, planned.CopyName);
                File.Copy(planned.Path, copy, overwrite: false);
                var bytes = new FileInfo(copy).Length;
                // MEASURED requirement: bytes and sha256 come from the COPY, not the source — a manifest
                // that describes the source proves nothing about what was actually stored.
                files.Add(new CheckpointFile(planned.Path, bytes, FileHash.Sha256(copy), planned.CopyName));
            }

            manifest = new CheckpointManifest(
                checkpointId,
                at.ToString("O"),
                document.Id,
                path,
                KindName(document.Kind),
                context.Revision,
                context.ApplicationId,
                saved,
                dirtyBefore,
                command.Label,
                files,
                document.Kind == DocumentKind.Assembly ? externalParts : null);

            // THE MANIFEST IS LAST: a folder without one is an unfinished point, and the list names it
            // unreadable instead of publishing it as whole.
            File.WriteAllText(
                Path.Combine(folder, CheckpointManifest.FileName),
                manifest.ToJson(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw CheckpointWriteFailure(folder, checkpointId, ex);
        }

        // The point is re-read from disk BEFORE the answer claims it: a copy that vanished between the
        // write and the answer would otherwise be published as whole.
        var settle = manifest.Verify(folder);
        return new JsonObject
        {
            ["checkpoint_id"] = checkpointId,
            ["path"] = folder,
            ["document_id"] = document.Id,
            ["document_path"] = path,
            ["revision"] = context.Revision,
            ["kind"] = KindName(document.Kind),
            ["files"] = FilesNode(files),
            ["bytes_total"] = files.Sum(file => file.Bytes),
            ["saved"] = saved,
            ["dirty_before"] = dirtyBefore,
            ["application_id"] = context.ApplicationId,
            ["label"] = command.Label,
            ["external_parts"] = document.Kind == DocumentKind.Assembly ? externalParts : null,
            ["notes"] = Notes(CheckpointCreateNotes(
                document.Kind, externalParts, files.Count, saved, dirtyComponents)),            ["verification"] = CheckpointVerification(
                "point_read_back_from_disk",
                settle.Count == 0,
                settle.Count == 0
                    ? $"файлов {files.Count}, байт {files.Sum(file => file.Bytes)}: копии совпадают с манифестом"
                    : string.Join("; ", settle),
                settle.Count == 0 ? Array.Empty<string>() : new[] { "point_not_re_read" }),
        };
    }

    // ---------------------------------------------------------------------------------------------
    // restore
    // ---------------------------------------------------------------------------------------------

    private object? CheckpointRestore(CheckpointCommand command)
    {
        RejectForeign(command, "restore");
        var checkpointId = RequireField(command.CheckpointId, "checkpoint_id");

        var (manifest, folder) = RequirePoint(checkpointId);

        // INVARIANT: the manifest and every copy are checked BEFORE the first write, so a damaged point
        // writes nothing at all — not even the files that are still intact.
        var problems = manifest.Verify(folder);
        if (problems.Count > 0)
        {
            throw new KompasContractException(
                ErrorCodes.CheckpointDamaged,
                $"Контрольная точка '{checkpointId}' неполна: {string.Join("; ", problems)}. Восстановление "
                + "не выполнялось, файлы не записаны.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["checkpoint_id"] = checkpointId,
                    ["path"] = folder,
                    ["problems"] = problems.ToArray(),
                });
        }

        var targets = manifest.Files
            .Select(file => Path.GetFullPath(file.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The named document is checked against the point BEFORE anything is closed: a typo must not
        // close a document that this point does not even contain.
        if (command.DocumentId is { Length: > 0 } wanted)
        {
            var named = _session.Documents.FirstOrDefault(document => document.Id == wanted);
            if (named is not null && (named.Path is null || !targets.Contains(Path.GetFullPath(named.Path))))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Документ {wanted} — не тот, что в контрольной точке '{checkpointId}': её файл "
                    + $"'{manifest.DocumentPath}'. Закрывать его ради восстановления нельзя.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["field"] = "document_id",
                        ["checkpoint_id"] = checkpointId,
                        ["document_path"] = manifest.DocumentPath,
                    });
            }
        }

        // EVERY open document holding a file of the point is closed with discard: restoring means
        // "return to the file of the point", and unsaved edits are exactly what that discards.
        var open = _session.Documents
            .Where(document => document.Path is not null && targets.Contains(Path.GetFullPath(document.Path)))
            .ToList();
        var closed = new List<string>();
        foreach (var document in open)
        {
            try
            {
                _session.CloseDocument(document, DirtyPolicy.Discard);
                closed.Add(document.Id);
            }
            catch (KompasContractException contract)
            {
                // The restore has NOT started: no file is written. What the close did (or failed to do)
                // is named, and the part of it that already happened is a partial effect.
                throw new KompasContractException(
                    contract.Code,
                    $"Восстановление не начато: не удалось закрыть документ {document.Id}: {contract.Message}",
                    contract.RetryPolicy,
                    partialEffects: closed.Count > 0 || contract.PartialEffects,
                    hresult: contract.HResult,
                    details: new Dictionary<string, object?>
                    {
                        ["checkpoint_id"] = checkpointId,
                        ["closed"] = closed.ToArray(),
                        ["files_not_written"] = targets.ToArray(),
                        ["reason"] = contract.Code,
                    });
            }
        }

        var (restored, failures) = CheckpointWriteBack.Write(manifest, folder, _restorePolicy);
        var failed = failures.Select(failure => FailedFile(failure.Path, failure.Reason)).ToList();

        var notes = new List<string>
        {
            "несохранённые правки после точки отброшены закрытием документа (dirty_policy=discard)",
            "все ссылки, взятые до восстановления, мертвы: body_ref, face_ref, edge_ref, sketch_ref, "
            + "feature_ref, component_ref относятся к прежнему document_id — перечитайте контекст",
            "повторять шаги с ПРЕЖНИМИ operation_id нельзя: журнал вернёт записанный исход, не выполнив "
            + "шаг, и модель останется прежней — нужны новые идентификаторы",
            "история отмены КОМПАСа не используется: восстановление — это файл и новый документ",
        };
        if (manifest.Files.Count > 1)
        {
            notes.Add($"точка сборки: файлов в точке {manifest.Files.Count} (верхний и компоненты) — "
                + "записываются все, заново открывается только верхний");
        }

        if (failed.Count > 0)
        {
            notes.Add("документ НЕ открыт заново: не все файлы записаны, точка сохранена, повтор возможен");
            return new JsonObject
            {
                ["checkpoint_id"] = checkpointId,
                ["path"] = folder,
                // The document is CLOSED and not reopened: its id addresses nothing, and publishing it
                // would offer a handle that fails with DOCUMENT_NOT_FOUND on the next call.
                ["document_id"] = null,
                ["document_path"] = manifest.DocumentPath,
                ["closed"] = new JsonArray(closed.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()),
                ["files_restored"] = new JsonArray(restored.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray()),
                ["files_failed"] = new JsonArray(failed.Select(row => (JsonNode?)row).ToArray()),
                ["reopened"] = false,
                ["document_id_after"] = null,
                ["revision_after"] = null,
                ["document_path_after"] = manifest.DocumentPath,
                ["partial_effects"] = true,
                ["notes"] = new JsonArray(notes.Select(note => (JsonNode?)JsonValue.Create(note)).ToArray()),
                ["verification"] = CheckpointVerification(
                    "files_written_equal_the_point",
                    false,
                    $"записано {restored.Count} из {manifest.Files.Count}, не записано {failed.Count}",
                    new[] { "not_all_files_written" }),
            };
        }

        // The files are back. Reopening is separate and may be refused without touching what was restored.
        DocumentEntry? after = null;
        var reopened = false;
        if (command.Reopen != false)
        {
            var applicationId = open.FirstOrDefault()?.ApplicationId
                ?? KnownApplication(manifest.ApplicationId);
            if (applicationId is null)
            {
                notes.Add("файлы восстановлены, но открыть заново нечем: в сеансе нет ни одного "
                    + "подключённого экземпляра КОМПАС — откройте файл через kompas_open_document");
            }
            else
            {
                after = _session.OpenDocument(new OpenDocumentCommand
                {
                    ApplicationId = applicationId,
                    Path = manifest.DocumentPath,
                    Access = DocumentAccess.Edit,
                });
                _session.ResetRebuildSettlement();
                _session.SettleBuiltModel(after);
                reopened = true;
            }
        }
        else
        {
            notes.Add("reopen=false: файл восстановлен, документ остаётся закрытым");
        }

        // The written files are re-read: "the copy was written back" is a claim about the DISK, and a
        // write the OS accepted is not the same fact as the bytes now lying in the file.
        var mismatched = new List<string>();
        foreach (var file in manifest.Files)
        {
            var hash = SafeSha(file.Path);
            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                mismatched.Add($"{file.Path}: sha256 {hash ?? "не прочитан"}, в точке {file.Sha256}");
            }
        }

        if (mismatched.Count > 0)
        {
            notes.Add("записанные файлы перечитаны и РАСХОДЯТСЯ с точкой: " + string.Join("; ", mismatched));
        }

        return new JsonObject
        {
            ["checkpoint_id"] = checkpointId,
            ["path"] = folder,
            ["document_id"] = after?.Id,
            ["document_path"] = manifest.DocumentPath,
            ["closed"] = new JsonArray(closed.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()),
            ["files_restored"] = new JsonArray(restored.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray()),
            ["files_failed"] = new JsonArray(),
            ["reopened"] = reopened,
            ["document_id_after"] = after?.Id,
            ["revision_after"] = after?.Revision,
            ["document_path_after"] = after?.Path ?? manifest.DocumentPath,
            ["partial_effects"] = false,
            ["notes"] = new JsonArray(notes.Select(note => (JsonNode?)JsonValue.Create(note)).ToArray()),
            ["verification"] = CheckpointVerification(
                "files_written_equal_the_point",
                mismatched.Count == 0,
                mismatched.Count == 0
                    ? $"записано и перечитано файлов {restored.Count}: {string.Join(", ", restored)}"
                    : string.Join("; ", mismatched),
                mismatched.Count == 0 ? Array.Empty<string>() : new[] { "restored_file_disagrees_with_point" }),
        };
    }

    // ---------------------------------------------------------------------------------------------
    // drop
    // ---------------------------------------------------------------------------------------------

    private object? CheckpointDrop(CheckpointCommand command)
    {
        RejectForeign(command, "drop");
        var checkpointId = RequireField(command.CheckpointId, "checkpoint_id");

        var (manifest, folder) = RequirePoint(checkpointId);
        var deleted = new List<string>();
        var failed = new List<JsonObject>();

        // THE MANIFEST GOES FIRST: an interrupted drop must not leave a list that promises a whole point.
        // If it cannot be deleted, nothing else is touched — the point still reads as complete.
        var manifestPath = Path.Combine(folder, CheckpointManifest.FileName);
        try
        {
            File.Delete(manifestPath);
            deleted.Add(manifestPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The manifest could not go, so NOTHING is deleted: a point whose copies are gone but whose
            // manifest stays would read as complete and restore garbage.
            throw new KompasContractException(
                ErrorCodes.CheckpointDamaged,
                $"Точку '{checkpointId}' удалить не удалось: манифест '{manifestPath}' не удаляется "
                + $"({ex.GetType().Name}: {ex.Message}). Остальные файлы не тронуты, точка осталась целой.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["checkpoint_id"] = checkpointId,
                    ["path"] = manifestPath,
                    ["reason"] = ex.GetType().Name,
                });
        }

        foreach (var file in manifest.Files)
        {
            var copy = CheckpointManifest.CopyPath(folder, file);
            if (copy is null)
            {
                // A copy name that is not a bare file name cannot be deleted safely: it is NAMED, and the
                // folder then stays (non-empty), so the list keeps calling the point unreadable.
                failed.Add(FailedFile(file.Path,
                    $"манифест называет копию не именем файла: '{file.CopyName}'"));
                continue;
            }

            try
            {
                if (File.Exists(copy))
                {
                    File.Delete(copy);
                    deleted.Add(copy);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                failed.Add(FailedFile(copy, $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        var dropped = false;
        if (failed.Count == 0)
        {
            try
            {
                Directory.Delete(folder, recursive: false);
                dropped = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                failed.Add(FailedFile(folder, $"каталог не удалён: {ex.GetType().Name}: {ex.Message}"));
            }
        }

        return new JsonObject
        {
            ["checkpoint_id"] = checkpointId,
            ["path"] = folder,
            ["document_id"] = manifest.DocumentId,
            ["document_path"] = manifest.DocumentPath,
            ["dropped"] = dropped,
            ["files_deleted"] = new JsonArray(deleted.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray()),
            ["files_failed"] = new JsonArray(failed.Select(row => (JsonNode?)row).ToArray()),
            ["partial_effects"] = failed.Count > 0,
            ["notes"] = Notes(
                dropped ? "точка удалена целиком" : null,
                failed.Count > 0
                    ? "манифест удалён первым: оставшийся каталог список назовёт unreadable, а не целой точкой"
                    : null),
            ["verification"] = CheckpointVerification(
                "point_folder_removed",
                dropped,
                dropped
                    ? $"каталог '{folder}' удалён, файлов удалено {deleted.Count}"
                    : $"каталог '{folder}' остался, не удалено файлов {failed.Count}",
                dropped ? Array.Empty<string>() : new[] { "point_folder_not_removed" }),
        };
    }

    // ---------------------------------------------------------------------------------------------
    // list
    // ---------------------------------------------------------------------------------------------

    private object? Checkpoints(IpcFrame request)
    {
        var command = Argument<ListCheckpointsCommand>(request);
        if (command.DocumentId is { Length: > 0 } && command.Path is { Length: > 0 })
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Заданы оба поля: document_id и path. Нужно ровно одно — путь берётся из контекста "
                + "документа либо называется прямо.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "path" });
        }

        string path;
        if (command.DocumentId is { Length: > 0 } documentId)
        {
            var context = _session.Context(_session.RequireDocument(documentId), includeTopology: false);
            if (string.IsNullOrWhiteSpace(context.Path))
            {
                throw new KompasContractException(
                    ErrorCodes.CheckpointNoFile,
                    $"У документа {documentId} нет файла на диске: контрольных точек по пути нет. Сохраните "
                    + "документ и повторите.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["document_id"] = documentId });
            }

            path = context.Path;
        }
        else if (command.Path is { Length: > 0 } given)
        {
            path = Path.GetFullPath(given);
        }
        else
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Нужно ровно одно поле: document_id (путь берётся из контекста) либо path (файл документа).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "document_id" });
        }

        var listing = _checkpoints.List(path);
        var points = new JsonArray();
        foreach (var point in listing.Points)
        {
            points.Add(new JsonObject
            {
                ["checkpoint_id"] = point.CheckpointId,
                ["created_at"] = point.CreatedAt,
                ["label"] = point.Label,
                ["revision"] = point.Revision,
                ["document_id"] = point.DocumentId,
                ["kind"] = point.Kind,
                ["saved"] = point.Saved,
                ["dirty_before"] = point.DirtyBefore,
                ["files"] = FilesNode(point.Files),
                ["files_count"] = point.Files.Count,
                ["bytes_total"] = point.BytesTotal,
            });
        }

        var unreadable = new JsonArray();
        foreach (var entry in listing.Unreadable)
        {
            unreadable.Add(new JsonObject
            {
                ["checkpoint_id"] = entry.CheckpointId,
                ["reason"] = entry.Reason,
            });
        }

        return new JsonObject
        {
            ["document_path"] = path,
            ["path"] = listing.Folder,
            ["limit"] = CheckpointStore.Limit,
            ["count"] = listing.Points.Count,
            ["checkpoints"] = points,
            ["unreadable"] = unreadable,
            ["verification"] = CheckpointVerification(
                "checkpoint_manifests_read",
                true,
                $"точек прочитано {listing.Points.Count}, каталогов без манифеста {listing.Unreadable.Count}",
                listing.Unreadable.Count == 0 ? Array.Empty<string>() : new[] { "unreadable_folders_listed" }),
        };
    }

    // ---------------------------------------------------------------------------------------------
    // helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>The <c>external_parts</c> mode of a point, or the NAMED refusal.</summary>
    /// <remarks>INVARIANT: the field belongs to an assembly only. A part and a drawing have ONE file, so a
    /// mode there would be accepted and IGNORED, and an accepted field that changes nothing looks like work.
    /// INVARIANT: the default PROTECTS the components; a point of the top file alone must be asked for.
    /// History: docs/decisions/files.md#checkpoint-assembly</remarks>
    internal static string CheckpointExternalParts(CheckpointCommand command, DocumentKind kind)
    {
        var requested = command.ExternalParts;
        if (requested is null)
        {
            return AssemblyCopyPlan.ModeCopy;
        }

        var allowed = new[] { AssemblyCopyPlan.ModeCopy, AssemblyCopyPlan.ModeReadOnly };
        if (kind != DocumentKind.Assembly)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Поле 'external_parts' относится только к сборке: у детали и чертежа один файл, и режим "
                + "там ничего не выбирает.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["field"] = "external_parts",
                    ["kind"] = KindName(kind),
                    ["allowed"] = allowed,
                });
        }

        if (!allowed.Contains(requested, StringComparer.Ordinal))
        {
            var details = new Dictionary<string, object?>
            {
                ["field"] = "external_parts",
                ["allowed"] = allowed,
            };
            ArgumentSuggestion.AddHints(details, new[] { requested }, allowed);
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Неизвестный режим external_parts: '{requested}'. Допустимо: copy (компоненты копируются) "
                + "или read_only (точка защищает только файл верхней сборки).",
                RetryPolicy.Never,
                details: details);
        }

        return requested;
    }

    /// <summary>The component graph of an assembly, as the structure read answers it.</summary>
    /// <remarks>INVARIANT: a structure the walk could not read, or a component whose source file was not
    /// read, is a NAMED refusal — never an empty graph: the point would then call itself a copy of the graph
    /// while holding the top file alone. History: docs/decisions/files.md#checkpoint-assembly</remarks>
    private IReadOnlyList<AssemblyComponentLink> ReadComponentGraph(DocumentEntry document)
    {
        var listed = _session.ListComponents(new ListComponentsCommand
        {
            DocumentId = document.Id,
            Recursive = true,
        });

        var unread = listed.Verification is { Level: not VerificationLevel.StructureChecked }
            ? listed.Notes.ToArray()
            : Array.Empty<string>();
        var unnamed = listed.Components
            .Where(row => string.IsNullOrWhiteSpace(row.SourcePath))
            .Select(row => row.Name ?? row.ComponentRef)
            .ToArray();
        if (unread.Length > 0 || unnamed.Length > 0)
        {
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                "Структура сборки не прочитана: копия графа не снята, потому что точка верхнего файла "
                + "обещала бы граф, которого в ней нет."
                + (unnamed.Length > 0
                    ? $" У компонентов не прочитан путь файла: {string.Join(", ", unnamed.Take(5))}."
                    : string.Empty)
                + (unread.Length > 0 ? " " + string.Join("; ", unread.Take(5)) : string.Empty),
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["unread"] = unread,
                    ["components_without_source"] = unnamed,
                });
        }

        var sourceByRef = listed.Components
            .Where(row => row.SourcePath is { Length: > 0 })
            .ToDictionary(row => row.ComponentRef, row => row.SourcePath, StringComparer.Ordinal);

        return listed.Components
            .Select(row => new AssemblyComponentLink(
                row.SourcePath ?? string.Empty,
                row.ParentRef is { } parent && sourceByRef.TryGetValue(parent, out var parentPath)
                    ? parentPath
                    : null,
                IsAssembly: row.IsDetail == false,
                // The structure read answers ONE ROW PER INSERTION, so the row IS one insertion; the
                // checkpoint counts FILES, and the plan keys them by source path.
                Insertions: 1,
                Depth: row.Depth))
            .ToArray();
    }

    /// <summary>What the caller has to know about the point it just took.</summary>
    private static string[] CheckpointCreateNotes(
        DocumentKind kind, string externalParts, int files, bool saved, IReadOnlyList<string> dirtyComponents)
    {
        var notes = new List<string> { "точка — копия ФАЙЛА: модель в памяти КОМПАСа она не заменяет" };
        if (saved)
        {
            notes.Add("документ сохранён перед копией (save_first=true)");
        }

        if (kind == DocumentKind.Assembly)
        {
            notes.Add(externalParts == AssemblyCopyPlan.ModeReadOnly
                ? "external_parts=read_only: компоненты не скопированы, точка защищает только файл верхней "
                  + "сборки; ссылки копии ведут на исходные файлы компонентов"
                : $"точка сборки — копия графа: файлов {files} (верхний и уникальные компоненты); ссылки "
                  + "копии ведут на исходные файлы, поэтому восстановление вернёт их прежними");
        }

        if (dirtyComponents.Count > 0)
        {
            notes.Add($"у компонентов есть несохранённые изменения ({string.Join(", ", dirtyComponents.Take(5))}), "
                + "поэтому копия снята с ФАЙЛА и этих правок в точке нет: сохраните их и снимите точку заново");
        }

        return notes.ToArray();
    }

    /// <summary>The point a restore or a drop names, or the NAMED refusal — checked for FORMAT before a
    /// path is built from the id.</summary>
    private (CheckpointManifest Manifest, string Folder) RequirePoint(string checkpointId)
    {
        var lookup = _checkpoints.Find(checkpointId);
        if (lookup.Manifest is not null && lookup.Folder is not null)
        {
            return (lookup.Manifest, lookup.Folder);
        }

        // A folder that exists but cannot be published is DAMAGED; anything else is "no such point".
        var damaged = lookup.Folder is not null;
        throw new KompasContractException(
            damaged ? ErrorCodes.CheckpointDamaged : ErrorCodes.CheckpointNotFound,
            $"{(damaged ? "Контрольная точка нечитаема" : "Контрольной точки нет")}: "
            + $"{lookup.Problem}. Существующие: {(lookup.KnownIds.Count == 0 ? "нет" : string.Join(", ", lookup.KnownIds))}.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["checkpoint_id"] = checkpointId,
                ["path"] = lookup.Folder,
                ["known_checkpoint_ids"] = lookup.KnownIds.ToArray(),
                ["reason"] = lookup.Problem,
            });
    }

    /// <summary>The application a restored file is opened in: the one that held it, else the recorded one,
    /// else the session's only instance. None is named, never guessed.</summary>
    private string? KnownApplication(string? recorded)
    {
        if (recorded is { Length: > 0 }
            && _session.Applications.Any(application => application.Id == recorded))
        {
            return recorded;
        }

        var applications = _session.Applications.ToList();
        return applications.Count == 1 ? applications[0].Id : null;
    }

    /// <summary>Refuse a field that does not belong to this action.</summary>
    /// <remarks>INVARIANT: the published schema declares the union of the three actions' fields, so only
    /// this check keeps "label on drop" from being accepted and ignored.
    /// History: docs/decisions/files.md#checkpoint-tool</remarks>
    internal static void RejectForeign(CheckpointCommand command, string action)
    {
        var fields = new (string Name, bool Used)[]
        {
            ("document_id", command.DocumentId is not null),
            ("checkpoint_id", command.CheckpointId is not null),
            ("label", command.Label is not null),
            ("save_first", command.SaveFirst is not null),
            ("reopen", command.Reopen is not null),
            ("external_parts", command.ExternalParts is not null),
        };

        var allowed = action switch
        {
            "create" => new[] { "document_id", "label", "save_first", "external_parts" },
            "restore" => new[] { "checkpoint_id", "document_id", "reopen" },
            _ => new[] { "checkpoint_id" },
        };

        foreach (var (name, used) in fields)
        {
            if (used && !allowed.Contains(name, StringComparer.Ordinal))
            {
                throw ForeignField(action, name);
            }
        }
    }

    private static KompasContractException ForeignField(string action, string field) =>
        new(ErrorCodes.InvalidArgument,
            $"Поле '{field}' не относится к действию {action}: для него допустимы "
            + (action switch
            {
                "create" => "document_id, label, save_first, external_parts",
                "restore" => "checkpoint_id, document_id, reopen",
                _ => "checkpoint_id",
            }) + ".",
            RetryPolicy.Never,
            details: ForeignFieldDetails(action, field));

    private static Dictionary<string, object?> ForeignFieldDetails(string action, string field)
    {
        var allowed = action switch
        {
            "create" => new[] { "document_id", "label", "save_first", "external_parts" },
            "restore" => new[] { "checkpoint_id", "document_id", "reopen" },
            _ => new[] { "checkpoint_id" },
        };
        var details = new Dictionary<string, object?>
        {
            ["field"] = field,
            ["action"] = action,
            ["allowed_fields"] = allowed,
        };
        ArgumentSuggestion.AddHints(details, new[] { field }, allowed);
        return details;
    }

    private static string RequireField(string? value, string field) =>
        value is { Length: > 0 } ? value : throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            $"Поле '{field}' обязательно для этого действия.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["field"] = field });

    private static KompasContractException CheckpointWriteFailure(
        string folder, string checkpointId, Exception ex) =>
        new(ErrorCodes.VerificationFailed,
            $"Контрольная точка '{checkpointId}' не записана: {ex.GetType().Name}: {ex.Message}. "
            + $"Каталог '{folder}' — незавершённая точка: список назовёт её unreadable.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["checkpoint_id"] = checkpointId,
                ["path"] = folder,
                ["reason"] = ex.GetType().Name,
            });

    private static string? SafeSha(string path)
    {
        try
        {
            return FileHash.Sha256(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static JsonObject FailedFile(string path, string reason) => new()
    {
        ["path"] = path,
        ["reason"] = reason,
    };

    /// <summary>What this answer actually checked, in the same shape every other tool publishes.</summary>
    /// <remarks>INVARIANT: <c>structure_checked</c> only when the named check passed AND nothing is
    /// unverified; otherwise <c>call_returned</c> with the unread aspect NAMED — a level above the evidence
    /// would be a claim the answer cannot support.
    /// History: docs/decisions/contracts.md#read-verification</remarks>
    private static JsonObject CheckpointVerification(string name, bool passed, string observed,
        IReadOnlyList<string> unverified) => new()
    {
        ["level"] = passed && unverified.Count == 0 ? "structure_checked" : "call_returned",
        ["checks"] = new JsonArray(new JsonObject
        {
            ["name"] = name,
            ["passed"] = passed,
            ["observed"] = observed,
            ["expected"] = null,
        }),
        ["unverified_aspects"] = new JsonArray(
            unverified.Select(note => (JsonNode?)JsonValue.Create(note)).ToArray()),
    };

    private static JsonArray FilesNode(IReadOnlyList<CheckpointFile> files) =>
        new(files
            .Select(file => (JsonNode?)new JsonObject
            {
                ["path"] = file.Path,
                ["copy_name"] = file.CopyName,
                ["bytes"] = file.Bytes,
                ["sha256"] = file.Sha256,
            })
            .ToArray());

    private static JsonArray Notes(params string?[] notes) =>
        new(notes.Where(note => note is not null).Select(note => (JsonNode?)JsonValue.Create(note)).ToArray());

    private static string KindName(DocumentKind kind) => kind switch
    {
        DocumentKind.Part => "part",
        DocumentKind.Assembly => "assembly",
        DocumentKind.Drawing => "drawing",
        DocumentKind.Fragment => "fragment",
        DocumentKind.Specification => "specification",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
