using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Interference;

namespace KompasMcp.Api5Adapter;

/// <summary>Removing chosen bodies of a part (SM-25) through the typed twin of the installed kAPI7.tlb.</summary>
/// <remarks>ROUTE: <c>ISurfaceContainer.BodySurfaceRemovers.Add()</c> ->
/// <c>IBodySurfaceRemover.DeletingObjects</c> (an array of <c>IBody7</c>) -> <c>Update()</c> -> rebuild.
/// Success is proved by the body list and feature states, never by <c>Update() = true</c>.
/// History: docs/decisions/part-ops.md#remove-body</remarks>
public partial class Api5Session
{
    private const string RemoveBodyFamily = "remove_body";
    private const int RemoveBodyMinimumMajor = 23;
    private const double RemoveBodySignatureTolerance = 1e-6;

    /// <summary>What is compared for one body between two reads.</summary>
    internal sealed record RemoveBodySignature(
        int? Reference,
        double? VolumeMm3,
        double[]? Min,
        double[]? Max,
        int FaceCount,
        int EdgeCount);

    /// <summary>The result of comparing the body set after removal with the requested one.</summary>
    internal sealed record RemoveBodySetVerdict(
        bool TargetsAbsent,
        bool CountMatches,
        bool OthersPreserved,
        string? Problem,
        IReadOnlyList<int> LeftTargetReferences);

    private sealed record RemoveBodyRow(
        ksBody Body,
        IBody7 Model,
        int Reference,
        double VolumeMm3,
        BoundingBoxDto Bounds,
        int FaceCount,
        int EdgeCount);

    internal sealed record RemoveBodyDependencyScan(
        List<string> Candidates,
        bool Complete,
        string Route,
        string Note);

    private sealed record RemoveBodyOperationSetRead(
        IReadOnlyList<int>? References,
        string? Problem);

    /// <summary>The documented page says v23; lower and an unread application version are refused.</summary>
    internal static bool RemoveBodyAvailable(string? applicationVersion) =>
        InterferenceRules.MajorVersion(applicationVersion) is { } major && major >= RemoveBodyMinimumMajor;

    internal static void ValidateRemoveBodyCommand(RemoveBodyCommand command) =>
        ValidateRemoveBodyRefs(command.BodyRefs);

    internal static void ValidateRemoveBodyRefs(IReadOnlyList<string>? bodyRefs)
    {
        if (bodyRefs is null || bodyRefs.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "body_refs пуст: укажите одно или несколько тел детали из kompas_list_bodies. "
                + "Модель не изменялась.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "body_refs" });
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bodyRef in bodyRefs)
        {
            if (string.IsNullOrWhiteSpace(bodyRef))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "body_refs содержит пустую строку. Модель не изменялась.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["field"] = "body_refs" });
            }

            if (!seen.Add(bodyRef))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Тело '{bodyRef}' указано в body_refs дважды. Модель не изменялась.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["field"] = "body_refs",
                        ["duplicate"] = bodyRef,
                    });
            }
        }
    }

    internal static string RemoveBodyRevisionOutcomeText(bool bumpedHere, bool bumpedEarlier) =>
        bumpedHere ? "поднята здесь" : bumpedEarlier ? "поднята раньше" : "не поднималась";

    internal static bool RemoveBodySetReadMatches(
        IReadOnlyList<int> requested, IReadOnlyList<int> read)
    {
        if (requested.Count != read.Count)
        {
            return false;
        }

        var wanted = requested.ToHashSet();
        var actual = read.ToHashSet();
        return wanted.Count == requested.Count && wanted.SetEquals(actual);
    }

    internal enum RemoveBodySetReadOutcome
    {
        Exact,
        RenumberedSameComposition,
        CountDiffers,
        CompositionNotProven,
    }

    /// <summary>Whether a changed read reference still proves the removal by the body composition.</summary>
    /// <remarks>MEASURED: DeletingObjects of a removal applied to a boolean result returns the reference
    /// of the boolean BASE body (A) after rebuild, while the remaining body set has the result's own
    /// reference. Only a different set size or an unproven composition stays a refusal.
    /// History: docs/decisions/part-ops.md#remove-body</remarks>
    internal static RemoveBodySetReadOutcome EvaluateRemoveBodySetRead(
        IReadOnlyList<int> requested, IReadOnlyList<int> read, RemoveBodySetVerdict composition)
    {
        if (RemoveBodySetReadMatches(requested, read))
        {
            return RemoveBodySetReadOutcome.Exact;
        }

        if (requested.Count != read.Count)
        {
            return RemoveBodySetReadOutcome.CountDiffers;
        }

        var proven = composition.Problem is null
                     && composition.TargetsAbsent
                     && composition.CountMatches
                     && composition.OthersPreserved;
        return proven
            ? RemoveBodySetReadOutcome.RenumberedSameComposition
            : RemoveBodySetReadOutcome.CompositionNotProven;
    }

    /// <summary>Whether the requested bodies left and every other body stayed with the same numbers.</summary>
    internal static RemoveBodySetVerdict EvaluateRemoveBodySets(
        IReadOnlyList<RemoveBodySignature> before,
        IReadOnlySet<int> targetReferences,
        IReadOnlyList<RemoveBodySignature> after)
    {
        string? problem = null;
        var left = after.Where(row => row.Reference is int reference
                                      && targetReferences.Contains(reference))
            .Select(row => row.Reference!.Value)
            .Distinct()
            .ToList();

        var targetRows = before.Where(row => row.Reference is int reference
                                            && targetReferences.Contains(reference))
            .ToList();
        var targetsAbsent = left.Count == 0 && after.All(row => row.Reference is not null);
        if (after.Any(row => row.Reference is null))
        {
            problem = "after_body_reference_not_read";
        }

        if (targetRows.Count != targetReferences.Count)
        {
            problem = "target_body_not_in_before_set";
        }

        var countMatches = after.Count == before.Count - targetRows.Count;
        var others = before.Where(row => row.Reference is not int reference
                                        || !targetReferences.Contains(reference)).ToList();
        var afterOthers = after.Where(row => row.Reference is not int reference
                                            || !targetReferences.Contains(reference)).ToList();
        var remaining = new List<RemoveBodySignature>(afterOthers);
        var othersPreserved = true;
        foreach (var expected in others)
        {
            var match = remaining.FindIndex(observed => SignaturesMatch(expected, observed));
            if (match < 0)
            {
                othersPreserved = false;
                break;
            }

            remaining.RemoveAt(match);
        }

        if (othersPreserved && remaining.Count > 0)
        {
            othersPreserved = false;
        }

        if (!othersPreserved && problem is null)
        {
            problem = "other_body_changed_or_disappeared";
        }

        return new RemoveBodySetVerdict(targetsAbsent, countMatches, othersPreserved, problem, left);
    }

    /// <summary>Replacing the set may BOTH remove and restore bodies: the old absent set returns.</summary>
    /// <remarks>MEASURED: replacing the set on a built operation restores the bodies the previous set
    /// removed and removes the new ones. Geometry of the restored bodies cannot be compared — they
    /// were absent before the call. History: docs/decisions/part-ops.md#remove-body</remarks>
    internal static RemoveBodySetVerdict EvaluateRemoveBodyUpdateSets(
        IReadOnlyList<RemoveBodySignature> before,
        IReadOnlySet<int> targetReferences,
        IReadOnlySet<int> previousAbsentReferences,
        IReadOnlyList<RemoveBodySignature> after)
    {
        var restored = previousAbsentReferences.Count(reference => !targetReferences.Contains(reference));
        var targetRows = before.Where(row => row.Reference is int reference
                                            && targetReferences.Contains(reference)).ToList();
        var left = after.Where(row => row.Reference is int reference
                                      && targetReferences.Contains(reference))
            .Select(row => row.Reference!.Value)
            .Distinct()
            .ToList();
        var targetsAbsent = left.Count == 0 && after.All(row => row.Reference is not null);
        var countMatches = after.Count == before.Count - targetRows.Count + restored;
        var remaining = after.Where(row => row.Reference is not int reference
                                           || !targetReferences.Contains(reference)).ToList();
        var othersPreserved = true;
        foreach (var expected in before.Where(row => row.Reference is not int reference
                                                     || !targetReferences.Contains(reference)))
        {
            var match = remaining.FindIndex(observed => SignaturesMatch(expected, observed));
            if (match < 0)
            {
                othersPreserved = false;
                break;
            }

            remaining.RemoveAt(match);
        }

        string? problem = null;
        if (!targetsAbsent)
        {
            problem = "target_body_remained";
        }
        else if (after.Any(row => row.Reference is null))
        {
            problem = "after_body_reference_not_read";
        }
        else if (!countMatches)
        {
            problem = "update_body_count_differs_from_expected";
        }
        else if (!othersPreserved)
        {
            problem = "other_body_changed_or_disappeared";
        }

        return new RemoveBodySetVerdict(targetsAbsent, countMatches, othersPreserved, problem, left);
    }

    private static bool SignaturesMatch(RemoveBodySignature left, RemoveBodySignature right)
    {
        if (left.VolumeMm3 is not double leftVolume || right.VolumeMm3 is not double rightVolume
            || left.Min is not { Length: 3 } leftMin || left.Max is not { Length: 3 } leftMax
            || right.Min is not { Length: 3 } rightMin || right.Max is not { Length: 3 } rightMax)
        {
            return false;
        }

        var volumeTolerance = RemoveBodySignatureTolerance
                              + Math.Abs(leftVolume) * BodyChangePolicy.VolumeNoiseRelative;
        if (Math.Abs(leftVolume - rightVolume) > volumeTolerance
            || left.FaceCount != right.FaceCount
            || left.EdgeCount != right.EdgeCount)
        {
            return false;
        }

        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(leftMin[axis] - rightMin[axis]) > RemoveBodySignatureTolerance
                || Math.Abs(leftMax[axis] - rightMax[axis]) > RemoveBodySignatureTolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static RemoveBodySignature SignatureOf(RemoveBodyRow row) =>
        new(row.Reference, row.VolumeMm3,
            [row.Bounds.MinMm[0], row.Bounds.MinMm[1], row.Bounds.MinMm[2]],
            [row.Bounds.MaxMm[0], row.Bounds.MaxMm[1], row.Bounds.MaxMm[2]],
            row.FaceCount, row.EdgeCount);

    public RemoveBodyResult RemoveBody(RemoveBodyCommand command)
    {
        ValidateRemoveBodyCommand(command);
        var document = RequireDocument(command.DocumentId);
        if (document.Kind != DocumentKind.Part)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Удаление тела выполняется только в документе-детали: в сборке и чертеже эта "
                + "операция не выполняется. Модель не изменялась.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = document.Kind.ToString() });
        }

        var applicationVersion = RequireApplication(document.ApplicationId).Version;
        if (!RemoveBodyAvailable(applicationVersion))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Удаление тела требует КОМПАС v23 и новее: маршрут проверен на v24 и v25, а подключена "
                + "версия «" + (applicationVersion ?? "не прочитана") + "». До вызова модель не "
                + "изменялась.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["application_version"] = applicationVersion,
                    ["minimum_major_version"] = RemoveBodyMinimumMajor,
                });
        }

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision)
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "контейнер не получен")
                + ". Удаление тела недостижимо. Модель не изменялась.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["bridge_failure"] = bridge.BridgeFailure });
        if (container is not ISurfaceContainerTwin surfaces)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IPart7 не отвечает как ISurfaceContainer: коллекция BodySurfaceRemovers недостижима, "
                + "а другого документированного маршрута нет. Модель не изменялась.",
                RetryPolicy.ReacquireContext);
        }

        var removers = ReadBodySurfaceRemovers(surfaces);
        var (rows, problem) = ReadRemoveBodyRows(document, bridge);
        if (problem is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Тела детали не прочитаны (" + problem + "): доказать результат удаления нечем. "
                + "Модель не изменялась.",
                RetryPolicy.ReacquireContext);
        }

        var targets = ResolveRemoveBodyTargets(document, bridge, command.BodyRefs, rows);
        if (targets.Count == rows.Count)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Запрошено удаление ВСЕХ тел детали: после него BodyCollection пуст, но GetMainBody "
                + "отдаёт пустое тело, и прочитать результат однозначно нельзя. Оставьте хотя бы одно "
                + "тело. Модель не изменялась.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["body_count"] = rows.Count,
                    ["requested_body_count"] = targets.Count,
                });
        }

        var targetReferences = targets.Select(row => row.Reference).ToHashSet();
        var dependencies = ScanRemoveBodyDependents(document, bridge, targets);
        if ((dependencies.Candidates.Count > 0 || !dependencies.Complete)
            && command.ConfirmDependents != true)
        {
            throw DependentRefusal(dependencies, "модели", command.BodyRefs);
        }

        var beforeStates = ReadRemoveBodyFeatureStates(document);
        var featureCountBefore = CountFeatures(document);
        var volumeBefore = rows.Sum(row => row.VolumeMm3);
        var beforeTree = TreeFeatureIdentities(document, KompasObjectTypes.BodySurfaceRemover);
        var revisionAtStart = document.Revision;
        IBodySurfaceRemoverTwin? remover = null;
        string? operationName = null;

        try
        {
            ClearKompasResult(document);
            remover = removers.Add();
            if (remover is null)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "ISurfaceContainer.BodySurfaceRemovers.Add() не отдал IBodySurfaceRemover: "
                    + "операция не создавалась.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?>
                    {
                        ["body_surface_removers_before"] = SafeRemoverCount(removers),
                    });
            }

            operationName = SafeRemoverName(remover);
            remover.set_DeletingObjects(targets.Select(row => (object)row.Model).ToArray());
            var updated = remover.Update();
            if (!updated)
            {
                throw RefuseRemoveBodyAfterMutation(
                    "remove_body_not_applied", "Update() операции удаления тела вернул false", null,
                    document, removers, remover, operationName, beforeTree, featureCountBefore,
                    rows, targets, targetReferences, revisionAtStart, beforeStates);
            }

            RebuildApi7AndSettle(container, document);
            BumpRevision(document, "remove_body");
            var entity = FindRemoveBodyTreeEntity(document, beforeTree, operationName);
            var featureReference = entity is null
                ? ReferenceForObject("feature", document, remover)
                : ReferenceForObject("feature", document, entity);
            FeatureState? stateAfter = entity is not null ? ReadFeatureState(entity) : null;
            var targetList = targets.Select(row => row.Reference).ToList();
            var setRead = ReadRemoveBodyOperationSet(remover);
            var (afterRows, afterProblem) = ReadRemoveBodyRows(document, bridge);
            var verdict = afterProblem is not null
                ? new RemoveBodySetVerdict(false, false, false, afterProblem, targetReferences.ToList())
                : EvaluateRemoveBodySets(
                    rows.Select(SignatureOf).ToList(),
                    targetReferences,
                    afterRows.Select(SignatureOf).ToList());
            var readOutcome = setRead.Problem is null
                ? EvaluateRemoveBodySetRead(targetList, setRead.References!, verdict)
                : (RemoveBodySetReadOutcome?)null;
            if (readOutcome == RemoveBodySetReadOutcome.CountDiffers)
            {
                throw RefuseRemoveBodyAfterMutation(
                    "remove_body_set_readback_mismatch",
                    "DeletingObjects после перестроения содержит другое число тел, чем задано: запрошено ["
                    + string.Join(", ", targetList) + "], прочитано ["
                    + string.Join(", ", setRead.References!) + "]",
                    null, document, removers, remover, operationName, beforeTree, featureCountBefore,
                    rows, targets, targetReferences, revisionAtStart, beforeStates, entity,
                    setRead.References, setRead.Problem);
            }
            var afterTree = FeatureTreeElements(document);
            var afterStates = afterTree.Select(element => ReadFeatureState(element.Entity)).ToList();
            var errors = BuildRemoveBodyErrors(
                document, beforeStates, afterStates, afterTree.Select(element => element.Entity).ToList());
            var newOtherError = errors.Any(error => error.NewError
                                                    && (entity is null
                                                        || !string.Equals(error.Name, stateAfter?.Name,
                                                            StringComparison.Ordinal)));
            var checks = new List<NamedCheck>
            {
                new("body_count_decreased_by_requested", verdict.CountMatches,
                    Observed: $"{rows.Count} → {afterRows.Count}, запрошено {targets.Count}",
                    Expected: "число тел уменьшилось ровно на запрошенное"),
                new("requested_bodies_absent", verdict.TargetsAbsent,
                    Observed: verdict.LeftTargetReferences.Count == 0
                        ? "запрошенных тел среди оставшихся нет"
                        : "остались ссылки [" + string.Join(", ", verdict.LeftTargetReferences) + "]",
                    Expected: "запрошенные тела отсутствуют"),
                new("other_bodies_preserved", verdict.OthersPreserved,
                    Observed: verdict.OthersPreserved
                        ? "объём, габарит, число граней и рёбер остальных тел не изменились"
                        : verdict.Problem ?? "остальные тела не совпали",
                    Expected: "незапрошенные тела сохранились с прежними числами"),
                new("no_new_feature_errors", !newOtherError,
                    Observed: errors.Count == 0
                        ? "признаков с ошибкой нет"
                        : "с ошибкой: " + string.Join("; ", errors.Select(error =>
                            error.Name + "=" + error.ObjectError)),
                    Expected: "новых ошибок у прежних признаков нет"),
                new("operation_feature_present", entity is not null,
                    Observed: entity is null ? "признак в дереве не найден" : "признак в дереве есть",
                    Expected: "операция удаления осталась в дереве"),
                new("operation_valid", stateAfter?.IsValid == true,
                    Observed: stateAfter is { } operationState
                        ? "valid=" + operationState.IsValid + ", error=" + operationState.ObjectError
                        : "состояние операции не прочитано",
                    Expected: "операция valid=true"),
            };
            if (setRead.Problem is null)
            {
                checks.Add(new NamedCheck(
                    "operation_set_read_back",
                    readOutcome == RemoveBodySetReadOutcome.Exact,
                    Observed: "DeletingObjects: [" + string.Join(", ", setRead.References!) + "]"
                        + (readOutcome == RemoveBodySetReadOutcome.RenumberedSameComposition
                            ? "; заданный набор: [" + string.Join(", ", targetList)
                              + "]; ссылки не совпали, состав тел подтверждён отдельно"
                            : string.Empty),
                    Expected: "прочитанный набор равен заданному"));
            }

            var requiredChecks = checks.Where(check => check.Name != "operation_set_read_back").ToList();
            if (!requiredChecks.All(check => check.Passed))
            {
                throw RefuseRemoveBodyAfterMutation(
                    "remove_body_verification_failed",
                    "результат удаления тела не подтверждён: "
                    + string.Join("; ", requiredChecks.Where(check => !check.Passed).Select(check =>
                        check.Name + ": " + check.Observed)),
                    null, document, removers, remover, operationName, beforeTree, featureCountBefore,
                    rows, targets, targetReferences, revisionAtStart, beforeStates, entity);
            }

            var volumeAfter = afterRows.Sum(row => row.VolumeMm3);
            var notes = new List<string>
            {
                "Удалено тел: " + targets.Count + "; осталось: " + afterRows.Count,
                "История сохранена: операция удаления осталась в дереве; удалить её — kompas_delete_feature, "
                + "и тела возвращаются (проверено на v24 и v25).",
                "Зависимые признаки, названные до вызова: "
                + (dependencies.Candidates.Count == 0
                    ? "нет"
                    : string.Join("; ", dependencies.Candidates)),
            };
            if (stateAfter?.ObjectError is int operationError && operationError != 0)
            {
                notes.Add("Операция удаления сообщает object_error=" + operationError
                    + " при valid=true и применённом результате; на v24 это наблюдалось для каждого "
                    + "применённого удаления, на v25 ошибка 0. Это ошибка самой операции, а не "
                    + "прежних признаков.");
            }

            var unverified = new List<string>();
            if (setRead.Problem is not null)
            {
                unverified.Add("operation_set_not_read — DeletingObjects после перестроения не "
                    + "прочитан (" + setRead.Problem + "); число и ссылки не подставлены");
            }
            else if (readOutcome == RemoveBodySetReadOutcome.RenumberedSameComposition)
            {
                unverified.Add("operation_set_renumbered — DeletingObjects после перестроения вернул "
                    + "ссылки [" + string.Join(", ", setRead.References!) + "] вместо заданных ["
                    + string.Join(", ", targetList) + "]; для тела-результата булевой операции это "
                    + "ссылка базового тела (измерено на v24 и v25); состав тел подтверждён по BodyCollection");
            }

            if (stateAfter is { } afterOperation && afterOperation.ObjectError != 0)
            {
                unverified.Add("operation_object_error_not_decoded — номер ошибки самой операции "
                    + "не расшифрован; на v24 он равен 54 применяемой операции, на v25 — 0");
            }

            var geometryChecks = checks.Where(check => check.Name is not "operation_valid").ToList();
            var level = geometryChecks.All(check => check.Passed)
                ? VerificationLevel.GeometryChecked
                : VerificationLevel.StructureChecked;

            return new RemoveBodyResult(
                ToDto(featureReference, "remove body"),
                targets.Select((row, index) => new RemovedBodyDto(
                    command.BodyRefs[index],
                    row.VolumeMm3,
                    row.Bounds,
                    row.FaceCount,
                    row.EdgeCount)).ToList(),
                afterRows.Select(row => new RemainingBodyDto(
                    BodyReference(document, row.Body),
                    row.VolumeMm3,
                    row.Bounds,
                    row.FaceCount,
                    row.EdgeCount)).ToList(),
                errors,
                rows.Count,
                afterRows.Count,
                volumeBefore,
                volumeAfter,
                dependencies.Candidates,
                new VerificationDto(level, checks, unverified),
                notes,
                Warnings: WarningsForRemoveBody(stateAfter));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw RefuseRemoveBodyAfterMutation(
                "remove_body_api7_com_failure", "вызов API7 при удалении тела прервался", ex,
                document, removers, remover, operationName, beforeTree, featureCountBefore,
                rows, targets, targetReferences, revisionAtStart, beforeStates);
        }
    }

    private static List<string>? WarningsForRemoveBody(FeatureState? stateAfter)
    {
        if (stateAfter?.ObjectError is not int error || error == 0)
        {
            return null;
        }

        return
        [
            "operation_object_error — сама операция удаления сообщает object_error=" + error
            + " при valid=true; результат проверен по телам, прежние признаки ошибок не получили",
        ];
    }

    private IBodySurfaceRemoversTwin ReadBodySurfaceRemovers(ISurfaceContainerTwin surfaces)
    {
        try
        {
            return surfaces.get_BodySurfaceRemovers()
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "ISurfaceContainer.BodySurfaceRemovers вернул null: коллекция недоступна.",
                    RetryPolicy.ReacquireContext);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "ISurfaceContainer.BodySurfaceRemovers не прочитался (" + ex.GetType().Name + ": "
                + ex.Message + "). Модель не изменялась.",
                RetryPolicy.ReacquireContext);
        }
    }

    private (List<RemoveBodyRow> Rows, string? Problem) ReadRemoveBodyRows(
        DocumentEntry document, Api7Bridge bridge)
    {
        var rows = new List<RemoveBodyRow>();
        try
        {
            var part = document.PartNow();
            if (part.BodyCollection() is not ksBodyCollection bodies)
            {
                return (rows, "BodyCollection не прочитана");
            }

            bodies.refresh();
            var count = bodies.GetCount();
            var elements = new List<ksBody>(count);
            for (var index = 0; index < count; index++)
            {
                var body = AsInterface<ksBody>(bodies.GetByIndex(index))
                           ?? (index == 0 ? AsInterface<ksBody>(part.GetMainBody()) : null);
                if (body is null)
                {
                    return (rows, $"тело #{index} не прочитано");
                }

                elements.Add(body);
            }

            // LIMIT: an empty BodyCollection after removing every body still hands back an EMPTY main body
            // wrapper (volume 0, no faces). It is not a body: adding it would report "one body remained".
            if (count == 0 && part.GetMainBody() is ksBody main)
            {
                var mainVolume = MassProperties(main, (uint)KompasUnits.MassMmKg)?.v;
                if (mainVolume is null || mainVolume > BodyChangePolicy.VolumeNoiseMm3)
                {
                    elements.Add(main);
                }
            }

            foreach (var body in elements)
            {
                if (bridge.TransferTo7(body) is not IBody7 model)
                {
                    return (rows, "тело не перенесено в IBody7: адрес тела не прочитан");
                }

                var reference = SafeInt(() => model.Reference);
                var volume = MassProperties(body, (uint)KompasUnits.MassMmKg)?.v;
                var edgeCount = CountUniqueEdges(body, out var faceCount);
                if (reference is null || volume is null || faceCount < 0 || edgeCount < 0)
                {
                    return (rows, "адрес, объём или топология тела не прочитаны");
                }

                rows.Add(new RemoveBodyRow(
                    body, model, reference.Value, volume.Value, ReadBodyBox(body),
                    faceCount, edgeCount));
            }

            return (rows, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (rows, ex.GetType().Name + ": " + ex.Message);
        }
    }

    private List<RemoveBodyRow> ResolveRemoveBodyTargets(
        DocumentEntry document, Api7Bridge bridge, IReadOnlyList<string> bodyRefs,
        IReadOnlyList<RemoveBodyRow> rows, bool updateSet = false)
    {
        var result = new List<RemoveBodyRow>();
        var seenReferences = new HashSet<int>();
        foreach (var bodyRef in bodyRefs)
        {
            var stored = References.Require(bodyRef, document.Id, document.Revision);
            if (stored.Kind != "body")
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Поле body_refs требует тело, а '{bodyRef}' указывает на {stored.Kind}. "
                    + "Модель не изменялась.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            if (stored.Payload is not ksBody body)
            {
                throw new KompasContractException(
                    ErrorCodes.StaleReference,
                    $"Ссылка '{bodyRef}' не несёт объекта тела. Модель не изменялась.",
                    RetryPolicy.ReacquireContext);
            }

            if (bridge.TransferTo7(body) is not IBody7 model)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"Тело '{bodyRef}' не перенесено в IBody7: подать его в DeletingObjects нечем. "
                    + "Модель не изменялась.",
                    RetryPolicy.ReacquireContext);
            }

            var reference = SafeInt(() => model.Reference);
            var row = reference is int number
                ? rows.FirstOrDefault(candidate => candidate.Reference == number)
                : null;
            if (row is null)
            {
                var hint = updateSet
                    ? " Тело, уже удалённое этой операцией, в новый набор включить нельзя: его ссылка "
                      + "устарела. Чтобы удалить ещё одно тело, вызовите kompas_remove_body отдельной "
                      + "операцией, указав в body_refs только это тело из оставшихся."
                    : string.Empty;
                throw new KompasContractException(
                    ErrorCodes.StaleReference,
                    $"Тело '{bodyRef}' не найдено в текущем составе тел документа: ссылка устарела или "
                    + "принадлежит другому документу. Модель не изменялась." + hint,
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["field"] = "body_refs" });
            }

            if (!seenReferences.Add(row.Reference))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Одно и то же тело указано в body_refs двумя разными ссылками. Модель не "
                    + "изменялась.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["field"] = "body_refs",
                        ["body_reference"] = row.Reference,
                    });
            }

            result.Add(row);
        }

        return result;
    }

    private RemoveBodyDependencyScan ScanRemoveBodyDependents(
        DocumentEntry document, Api7Bridge bridge, IReadOnlyList<RemoveBodyRow> targets)
    {
        var candidates = new List<string>();
        var complete = true;
        var targetReferences = targets.Select(row => row.Reference).ToHashSet();
        try
        {
            var tree = FeatureTreeElements(document);
            var info = new List<(string Name, int Type, IReadOnlyList<int>? Results)>(tree.Count);
            foreach (var (_, entity, name) in tree)
            {
                if (entity.type == KompasObjectTypes.BodySurfaceRemover)
                {
                    info.Add((name, entity.type, new List<int>()));
                    continue;
                }

                var feature = entity.GetFeature() as ksFeature;
                if (feature is null || feature.BodyCollection() is not ksBodyCollection collection)
                {
                    info.Add((name, entity.type, null));
                    continue;
                }

                var references = new List<int>();
                var readable = true;
                for (var index = 0; index < collection.GetCount(); index++)
                {
                    if (collection.GetByIndex(index) is not ksBody body
                        || bridge.TransferTo7(body) is not IBody7 model
                        || SafeInt(() => model.Reference) is not int number)
                    {
                        readable = false;
                        break;
                    }

                    references.Add(number);
                }

                info.Add((name, entity.type, readable ? references : null));
            }

            var scan = RemoveBodyFeatureDependents(info, targetReferences);
            candidates.AddRange(scan.Candidates);
            complete = scan.Complete;

            // A sketch placed ON a face of a removed body can carry a feature of ANOTHER body.
            var faceEntities = new List<object>();
            foreach (var target in targets)
            {
                if (target.Body.FaceCollection() is not ksFaceCollection faces)
                {
                    complete = false;
                    continue;
                }

                for (var index = 0; index < faces.GetCount(); index++)
                {
                    if (faces.GetByIndex(index) is ksFaceDefinition face
                        && face.GetEntity() is object faceEntity)
                    {
                        faceEntities.Add(faceEntity);
                    }
                }
            }

            if (faceEntities.Count > 0
                && document.PartNow().EntityCollection(KompasObjectTypes.Of(KompasObjectTypes.Sketch))
                    is ksEntityCollection sketches)
            {
                for (var index = 0; index < sketches.GetCount(); index++)
                {
                    if (sketches.GetByIndex(index) is not ksEntity sketch)
                    {
                        continue;
                    }

                    var support = SketchSupportPlane(sketch);
                    if (support is null
                        || !faceEntities.Any(faceEntity => SameComObject(support, faceEntity)))
                    {
                        continue;
                    }

                    foreach (var (_, entity, featureName) in tree)
                    {
                        var used = SketchOfDefinition(entity);
                        if (used is not null && SameComObject(used, sketch)
                            && !candidates.Contains(featureName, StringComparer.Ordinal))
                        {
                            candidates.Add(featureName);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            complete = false;
            candidates.Add("ошибка чтения связей: " + ex.GetType().Name);
        }

        return new RemoveBodyDependencyScan(
            candidates, complete,
            "тела результатов признаков и эскизы на гранях удаляемых тел",
            complete
                ? "перечень построен; достоверной обратной связи «признак зависит от тела» в API нет"
                : "часть связей не прочитана: перечень неполон");
    }

    /// <summary>Candidate dependents the feature tree names for the target bodies.</summary>
    /// <remarks>INVARIANT: every feature after a source is examined, so a feature of another body does
    /// not end the walk. DOC: <c>ksFeature.BodyCollection()</c> - <c>ksfeature_bodycollection.html</c>
    /// in v25, linked by <c>ksfeature_methods.html</c> in v24. MEASURED: an extrusion reports its own
    /// body there; a fillet, hole or cut reports none. A feature with its own OTHER body is proven to
    /// stand on it; a feature with no own body or with unread bodies stays a candidate, and unread
    /// bodies also make the list incomplete. History: docs/decisions/part-ops.md#remove-body</remarks>
    internal static (List<string> Candidates, bool Complete) RemoveBodyFeatureDependents(
        IReadOnlyList<(string Name, int Type, IReadOnlyList<int>? Results)> features,
        IReadOnlySet<int> targetReferences)
    {
        var candidates = new List<string>();
        var complete = true;
        foreach (var targetReference in targetReferences)
        {
            var sources = new List<int>();
            for (var index = 0; index < features.Count; index++)
            {
                if (features[index].Results is { } results && results.Contains(targetReference))
                {
                    sources.Add(index);
                }
            }

            if (sources.Count == 0)
            {
                complete = false;
                continue;
            }

            foreach (var source in sources)
            {
                for (var index = source + 1; index < features.Count; index++)
                {
                    var current = features[index];
                    if (current.Type == KompasObjectTypes.BodySurfaceRemover)
                    {
                        continue;
                    }

                    if (current.Results is null)
                    {
                        complete = false;
                        if (!candidates.Contains(current.Name, StringComparer.Ordinal))
                        {
                            candidates.Add(current.Name);
                        }

                        continue;
                    }

                    if (current.Results.Count == 0
                        && !candidates.Contains(current.Name, StringComparer.Ordinal))
                    {
                        candidates.Add(current.Name);
                    }
                }
            }
        }

        return (candidates, complete);
    }

    internal static KompasContractException DependentRefusal(
        RemoveBodyDependencyScan dependencies, string where, IReadOnlyList<string> bodyRefs)
    {
        var list = dependencies.Candidates.Count == 0
            ? "перечень зависимых построить не удалось: " + dependencies.Note
            : "зависимые признаки: " + string.Join("; ", dependencies.Candidates);
        return new KompasContractException(
            ErrorCodes.DependentFeatures,
            $"С телами {string.Join(", ", bodyRefs)} в {where} связаны признаки или связь не "
            + $"прочитана ({list}). Без confirm_dependents=true удаление не выполняется, модель не "
            + "изменяется. Маршрут перечня: " + dependencies.Route + "; " + dependencies.Note + ".",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["candidate_dependents"] = dependencies.Candidates,
                ["body_refs"] = bodyRefs,
                ["dependent_route"] = dependencies.Route,
                ["dependent_route_note"] = dependencies.Note,
                ["dependent_list_complete"] = dependencies.Complete,
            });
    }

    private ksEntity? FindRemoveBodyTreeEntity(
        DocumentEntry document, IReadOnlySet<string> beforeTree, string? operationName)
    {
        return FindNewTreeFeature(document, KompasObjectTypes.BodySurfaceRemover, beforeTree)
               ?? (operationName is null
                   ? null
                   : FindUniqueTreeEntity(document, operationName, KompasObjectTypes.BodySurfaceRemover));
    }

    private IBodySurfaceRemoverTwin? ReadRemoveBodyOperation(DocumentEntry document, string? name)
    {
        if (name is null)
        {
            return null;
        }

        try
        {
            var container = BridgeFor(document).ContainerFor(
                document.Document3D, document.Id, document.Revision);
            if (container is not ISurfaceContainerTwin surfaces
                || surfaces.get_BodySurfaceRemovers() is not { } removers)
            {
                return null;
            }

            for (var index = 0; index < removers.get_Count(); index++)
            {
                var remover = removers.get_BodySurfaceRemover(index);
                if (remover is not null
                    && string.Equals(SafeRemoverName(remover), name, StringComparison.Ordinal))
                {
                    return remover;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        return null;
    }

    private RemoveBodyDto? ReadRemoveBodyFeature(
        DocumentEntry document, ksEntity entity, out string? note)
    {
        note = null;
        var remover = ReadRemoveBodyOperation(document, entity.name);
        if (remover is null)
        {
            note = "операция удаления тела не сопоставлена с элементом коллекции BodySurfaceRemovers";
            return null;
        }

        try
        {
            var raw = remover.get_DeletingObjects();
            if (raw is null)
            {
                note = "DeletingObjects вернул null: сколько тел удаляет операция, не прочитано";
                return new RemoveBodyDto(null, null);
            }

            var items = ArrayItems(raw);
            var references = new List<int>();
            foreach (var item in items)
            {
                if (item is IBody7 body && SafeInt(() => body.Reference) is int number)
                {
                    references.Add(number);
                    continue;
                }

                note = "элемент DeletingObjects не отвечает IBody7: ссылки тел прочитаны не полностью";
                return new RemoveBodyDto(items.Count, references);
            }

            return new RemoveBodyDto(items.Count, references);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            note = "DeletingObjects не прочитался (" + ex.GetType().Name + ": " + ex.Message + ")";
            return null;
        }
    }

    private List<FeatureState> ReadRemoveBodyFeatureStates(DocumentEntry document) =>
        FeatureTreeElements(document).Select(element => ReadFeatureState(element.Entity)).ToList();

    private List<ErroredFeatureDto> BuildRemoveBodyErrors(
        DocumentEntry document, IReadOnlyList<FeatureState> before, IReadOnlyList<FeatureState> after,
        IReadOnlyList<ksEntity> afterEntities)
    {
        var result = new List<ErroredFeatureDto>();
        for (var index = 0; index < after.Count; index++)
        {
            var state = after[index];
            if (state.ObjectError == 0)
            {
                continue;
            }

            FeatureState? previous = index < before.Count ? before[index] : null;
            var sameFeature = previous is { } previousState
                              && string.Equals(previousState.Name, state.Name, StringComparison.Ordinal)
                              && string.Equals(previousState.OwnerName, state.OwnerName,
                                  StringComparison.Ordinal);
            var isNew = !sameFeature || previous is { ObjectError: 0 };
            var featureRef = index < afterEntities.Count
                ? ReferenceForObject("feature", document, afterEntities[index]).Id
                : null;
            result.Add(new ErroredFeatureDto(
                state.Name,
                featureRef,
                state.ObjectError,
                isNew));
        }

        return result;
    }

    private KompasContractException RefuseRemoveBodyAfterMutation(
        string code, string message, Exception? failure, DocumentEntry document,
        IBodySurfaceRemoversTwin removers, IBodySurfaceRemoverTwin? remover, string? name,
        IReadOnlySet<string> beforeTree, int featuresBefore, IReadOnlyList<RemoveBodyRow> beforeRows,
        IReadOnlyList<RemoveBodyRow> targets, IReadOnlySet<int> targetReferences,
        long revisionAtStart, IReadOnlyList<FeatureState>? beforeStates = null,
        ksEntity? knownEntity = null, IReadOnlyList<int>? deletingObjectsRead = null,
        string? deletingObjectsProblem = null)
    {
        SettleAfterMutation(document);
        var revisionBefore = document.Revision;
        var revisionMovedBeforeHandler = !FailureNeedsRevisionBump(revisionAtStart, revisionBefore);
        var entity = knownEntity
                     ?? FindNewTreeFeature(document, KompasObjectTypes.BodySurfaceRemover, beforeTree)
                     ?? (name is null
                         ? null
                         : FindUniqueTreeEntity(document, name, KompasObjectTypes.BodySurfaceRemover));
        if (entity is null && remover is not null)
        {
            name ??= SafeRemoverName(remover);
            if (name is not null)
            {
                entity = FindUniqueTreeEntity(document, name, KompasObjectTypes.BodySurfaceRemover)
                         ?? FindUniqueTreeEntity(document, name);
            }
        }

        var bumped = false;
        if (FailureNeedsRevisionBump(revisionAtStart, document.Revision)
            && (remover is not null || entity is not null))
        {
            BumpRevision(document, "remove_body.failure");
            bumped = true;
        }

        var (afterRows, afterProblem) = ReadRemoveBodyRows(document, BridgeFor(document));
        var afterTree = FeatureTreeElements(document);
        var afterStates = afterTree.Select(element => ReadFeatureState(element.Entity)).ToList();
        var errors = beforeStates is null
            ? new List<ErroredFeatureDto>()
            : BuildRemoveBodyErrors(
                document, beforeStates, afterStates, afterTree.Select(element => element.Entity).ToList());
        var featureRef = entity is null
            ? null
            : ReferenceForObject("feature", document, entity).Id;
        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["message"] = message,
            ["exception_type"] = failure?.GetType().Name,
            ["exception_message"] = failure?.Message,
            ["feature_name"] = name,
            ["feature_ref"] = featureRef,
            ["feature_left_in_tree"] = entity is not null,
            ["body_count_before"] = beforeRows.Count,
            ["body_count_after"] = afterRows.Count,
            ["requested_body_count"] = targets.Count,
            ["body_surface_removers_after"] = SafeRemoverCount(removers),
            ["bodies_before"] = beforeRows.Select(row =>
                row.Reference.ToString(CultureInfo.InvariantCulture)).ToList(),
            ["bodies_after"] = afterRows.Select(row =>
                row.Reference.ToString(CultureInfo.InvariantCulture)).ToList(),
            ["target_references"] = targetReferences.ToList(),
            ["deleting_objects_read"] = deletingObjectsRead?.ToList(),
            ["deleting_objects_problem"] = deletingObjectsProblem,
            ["features_before"] = featuresBefore,
            ["features_after"] = CountFeatures(document),
            ["errors"] = errors,
            ["volume_before_mm3"] = beforeRows.Sum(row => row.VolumeMm3),
            ["volume_after_mm3"] = afterRows.Count == 0 ? 0d : afterRows.Sum(row => row.VolumeMm3),
            ["bodies_read_problem"] = afterProblem,
            ["revision_at_start"] = revisionAtStart,
            ["revision_before"] = revisionBefore,
            ["revision_after"] = document.Revision,
            ["revision_bumped"] = bumped,
            ["revision_outcome"] = RemoveBodyRevisionOutcomeText(bumped, revisionMovedBeforeHandler),
            ["partial_effects"] = true,
            ["response_says_partial"] = true,
        };
        AddKompasFailure(snapshot, ReadKompasFailure(document));
        var details = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["feature_ref"] = featureRef,
            ["partial_effects"] = true,
            ["failure_snapshot"] = snapshot,
        };
        var featureText = featureRef is null
            ? " Признак в дереве не найден."
            : $" Операция осталась в дереве: удалить её можно kompas_delete_feature по feature_ref '{featureRef}'.";
        var text = message + (failure is null
            ? string.Empty
            : " (" + failure.GetType().Name + ": " + failure.Message + ")") + featureText
            + " Ревизия: " + RemoveBodyRevisionOutcomeText(bumped, revisionMovedBeforeHandler) + ".";
        return new KompasContractException(
            ErrorCodes.GeometryFailed, text, RetryPolicy.ReacquireContext, partialEffects: true,
            details: details);
    }

    private static string? SafeRemoverName(IBodySurfaceRemoverTwin? remover)
    {
        try
        {
            return remover?.get_Name();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static int? SafeRemoverCount(IBodySurfaceRemoversTwin removers)
    {
        try
        {
            return removers.get_Count();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private UpdateFeatureResult UpdateRemoveBody(
        DocumentEntry document, ksEntity entity, UpdateFeatureCommand command, int featuresBefore,
        FeatureState stateBefore)
    {
        ValidateRemoveBodyRefs(command.BodyRefs);
        var applicationVersion = RequireApplication(document.ApplicationId).Version;
        if (!RemoveBodyAvailable(applicationVersion))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Правка операции удаления тела требует КОМПАС v23 и новее; подключена версия «"
                + (applicationVersion ?? "не прочитана") + "». Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["application_version"] = applicationVersion,
                    ["minimum_major_version"] = RemoveBodyMinimumMajor,
                });
        }

        var bridge = BridgeFor(document);
        var remover = ReadRemoveBodyOperation(document, entity.name)
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Операция удаления тела не сопоставлена с элементом коллекции BodySurfaceRemovers: "
                + "правка набора тел недоступна. Признак не изменён.",
                RetryPolicy.ReacquireContext);
        var oldSet = ReadRemoveBodyOperationSet(remover);
        if (oldSet.Problem is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Прежний набор тел операции не прочитан (" + oldSet.Problem + "): заменить его, не "
                + "зная прежнего, нельзя. Признак не изменён, set_DeletingObjects не вызывался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["field"] = "DeletingObjects",
                    ["deleting_objects_problem"] = oldSet.Problem,
                });
        }

        var (rows, problem) = ReadRemoveBodyRows(document, bridge);
        if (problem is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Тела детали не прочитаны (" + problem + "): правка набора не проверена. Признак не "
                + "изменён.",
                RetryPolicy.ReacquireContext);
        }

        var targets = ResolveRemoveBodyTargets(document, bridge, command.BodyRefs!, rows, updateSet: true);
        var targetReferences = targets.Select(row => row.Reference).ToHashSet();
        var dependencies = ScanRemoveBodyDependents(document, bridge, targets);
        if ((dependencies.Candidates.Count > 0 || !dependencies.Complete)
            && command.ConfirmDependents != true)
        {
            throw DependentRefusal(dependencies, "новом наборе удаляемых тел", command.BodyRefs!);
        }

        var beforeStates = ReadRemoveBodyFeatureStates(document);
        var beforeTree = TreeFeatureIdentities(document, KompasObjectTypes.BodySurfaceRemover);
        var revisionAtStart = document.Revision;
        try
        {
            remover.set_DeletingObjects(targets.Select(row => (object)row.Model).ToArray());
            if (!remover.Update())
            {
                throw RefuseRemoveBodyAfterMutation(
                    "remove_body_update_not_applied", "Update() операции удаления тела вернул false",
                    null, document, ReadBodySurfaceRemoversUnsafe(document), remover, entity.name,
                    beforeTree, featuresBefore, rows, targets, targetReferences, revisionAtStart,
                    beforeStates, entity);
            }

            RebuildApi7AndSettle(BridgeFor(document).ContainerFor(
                document.Document3D, document.Id, document.Revision)!, document);
            BumpRevision(document, "remove_body.update");
            var stateAfter = ReadFeatureState(entity);
            var targetList = targets.Select(row => row.Reference).ToList();
            var newSet = ReadRemoveBodyOperationSet(remover);
            var (afterRows, afterProblem) = ReadRemoveBodyRows(document, bridge);
            var previousAbsent = oldSet.References!.ToHashSet();
            var verdict = afterProblem is not null
                ? new RemoveBodySetVerdict(false, false, false, afterProblem, targetReferences.ToList())
                : EvaluateRemoveBodyUpdateSets(
                    rows.Select(SignatureOf).ToList(),
                    targetReferences,
                    previousAbsent,
                    afterRows.Select(SignatureOf).ToList());
            var readOutcome = newSet.Problem is null
                ? EvaluateRemoveBodySetRead(targetList, newSet.References!, verdict)
                : (RemoveBodySetReadOutcome?)null;
            if (readOutcome == RemoveBodySetReadOutcome.CountDiffers)
            {
                throw RefuseRemoveBodyAfterMutation(
                    "remove_body_update_readback_mismatch",
                    "DeletingObjects после перестроения содержит другое число тел, чем новый набор: "
                    + "запрошено [" + string.Join(", ", targetList) + "], прочитано ["
                    + string.Join(", ", newSet.References!) + "]",
                    null, document, ReadBodySurfaceRemoversUnsafe(document), remover, entity.name,
                    beforeTree, featuresBefore, rows, targets, targetReferences, revisionAtStart,
                    beforeStates, entity, newSet.References, newSet.Problem);
            }
            var afterTree = FeatureTreeElements(document);
            var afterStates = afterTree.Select(element => ReadFeatureState(element.Entity)).ToList();
            var errors = BuildRemoveBodyErrors(
                document, beforeStates, afterStates, afterTree.Select(element => element.Entity).ToList());
            var newOtherError = errors.Any(error => error.NewError
                                                    && !string.Equals(error.Name, stateAfter.Name,
                                                        StringComparison.Ordinal));
            var checks = new List<NamedCheck>
            {
                new("body_count_decreased_by_requested", verdict.CountMatches,
                    Observed: $"{rows.Count} → {afterRows.Count}, запрошено {targets.Count}",
                    Expected: "число тел уменьшилось ровно на запрошенный новый набор"),
                new("requested_bodies_absent", verdict.TargetsAbsent,
                    Observed: verdict.LeftTargetReferences.Count == 0
                        ? "новых запрошенных тел среди оставшихся нет"
                        : "остались ссылки [" + string.Join(", ", verdict.LeftTargetReferences) + "]",
                    Expected: "новый набор тел отсутствует"),
                new("other_bodies_preserved", verdict.OthersPreserved,
                    Observed: verdict.OthersPreserved
                        ? "остальные тела сохранили объём, габарит и топологию"
                        : verdict.Problem ?? "остальные тела не совпали",
                    Expected: "тела вне нового набора сохранены"),
                new("no_new_feature_errors", !newOtherError,
                    Observed: errors.Count == 0
                        ? "признаков с ошибкой нет"
                        : "с ошибкой: " + string.Join("; ", errors.Select(error =>
                            error.Name + "=" + error.ObjectError)),
                    Expected: "новых ошибок у прежних признаков нет"),
                new("operation_valid", stateAfter.IsValid == true,
                    Observed: "valid=" + stateAfter.IsValid + ", error=" + stateAfter.ObjectError,
                    Expected: "операция valid=true"),
            };
            if (newSet.Problem is null)
            {
                checks.Add(new NamedCheck(
                    "operation_set_read_back",
                    readOutcome == RemoveBodySetReadOutcome.Exact,
                    Observed: "DeletingObjects: [" + string.Join(", ", newSet.References!) + "]"
                        + (readOutcome == RemoveBodySetReadOutcome.RenumberedSameComposition
                            ? "; новый набор: [" + string.Join(", ", targetList)
                              + "]; ссылки не совпали, состав тел подтверждён отдельно"
                            : string.Empty),
                    Expected: "прочитанный набор равен новому"));
            }

            var requiredChecks = checks.Where(check => check.Name != "operation_set_read_back").ToList();
            if (!requiredChecks.All(check => check.Passed))
            {
                throw RefuseRemoveBodyAfterMutation(
                    "remove_body_update_verification_failed",
                    "замена набора тел не подтверждена: "
                    + string.Join("; ", requiredChecks.Where(check => !check.Passed).Select(check =>
                        check.Name + ": " + check.Observed)),
                    null, document, ReadBodySurfaceRemoversUnsafe(document), remover, entity.name,
                    beforeTree, featuresBefore, rows, targets, targetReferences, revisionAtStart,
                    beforeStates, entity);
            }

            var unverified = new List<string>();
            if (newSet.Problem is not null)
            {
                unverified.Add("operation_set_not_read — DeletingObjects после перестроения не "
                    + "прочитан (" + newSet.Problem + "); число и ссылки не подставлены");
            }
            else if (readOutcome == RemoveBodySetReadOutcome.RenumberedSameComposition)
            {
                unverified.Add("operation_set_renumbered — DeletingObjects после перестроения вернул "
                    + "ссылки [" + string.Join(", ", newSet.References!) + "] вместо заданных ["
                    + string.Join(", ", targetList) + "]; для тела-результата булевой операции это "
                    + "ссылка базового тела (измерено на v24 и v25); состав тел подтверждён по BodyCollection");
            }

            var restored = oldSet.References!.Count(reference => !targetReferences.Contains(reference));
            if (restored > 0)
            {
                unverified.Add("previous_set_restored_geometry_not_compared — прежним набором было "
                    + "удалено тел: " + restored + "; после замены набора они возвращены (число тел "
                    + "сошлось), но геометрия возвращённых тел не сравнивалась");
            }

            if (stateAfter.ObjectError != 0)
            {
                unverified.Add("operation_object_error_not_decoded — operation object_error="
                    + stateAfter.ObjectError);
            }

            return new UpdateFeatureResult(
                ToDto(References.Require(command.FeatureRef, document.Id, document.Revision),
                    stateBefore.Name),
                RemoveBodyFamily,
                true,
                CountFeatures(document),
                rows.Sum(row => row.VolumeMm3),
                afterRows.Sum(row => row.VolumeMm3),
                null,
                null,
                new VerificationDto(
                    checks.All(check => check.Passed)
                        ? VerificationLevel.GeometryChecked
                        : VerificationLevel.StructureChecked,
                    checks,
                    unverified),
                Warnings: WarningsForRemoveBody(stateAfter),
                RemoveBodyReadBack: newSet.Problem is null
                    ? new RemoveBodyDto(newSet.References!.Count, newSet.References)
                    : null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw RefuseRemoveBodyAfterMutation(
                "remove_body_update_com_failure", "вызов API7 при правке операции удаления тела "
                + "прервался", ex, document, ReadBodySurfaceRemoversUnsafe(document), remover,
                entity.name, beforeTree, featuresBefore, rows, targets, targetReferences,
                revisionAtStart, beforeStates, entity);
        }
    }

    private static RemoveBodyOperationSetRead ReadRemoveBodyOperationSet(
        IBodySurfaceRemoverTwin? remover)
    {
        if (remover is null)
        {
            return new RemoveBodyOperationSetRead(null, "операция не получена");
        }

        try
        {
            var raw = remover.get_DeletingObjects();
            if (raw is null)
            {
                return new RemoveBodyOperationSetRead(null, "DeletingObjects вернул null");
            }

            var items = raw is Array array
                ? array.Cast<object?>().ToArray()
                : new object?[] { raw };
            var references = new List<int>(items.Length);
            foreach (var item in items)
            {
                if (item is not IBody7 body)
                {
                    return new RemoveBodyOperationSetRead(
                        null, "элемент DeletingObjects не отвечает IBody7");
                }

                var reference = SafeInt(() => body.Reference);
                if (reference is not int number)
                {
                    return new RemoveBodyOperationSetRead(
                        null, "IBody7.Reference элемента DeletingObjects не прочитан");
                }

                references.Add(number);
            }

            return new RemoveBodyOperationSetRead(references, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return new RemoveBodyOperationSetRead(
                null, ex.GetType().Name + ": " + ex.Message);
        }
    }

    private IBodySurfaceRemoversTwin ReadBodySurfaceRemoversUnsafe(DocumentEntry document)
    {
        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision)
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился при отказе операции удаления тела.",
                RetryPolicy.ReacquireContext);
        if (container is not ISurfaceContainerTwin surfaces)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "ISurfaceContainer недостижим при отказе операции удаления тела.",
                RetryPolicy.ReacquireContext);
        }

        return ReadBodySurfaceRemovers(surfaces);
    }
}
