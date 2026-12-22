using System.Runtime.InteropServices;
using Kompas6API5;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;

namespace KompasMcp.Api5Adapter;

/// <summary>Array of part operations by points (profile <c>part-ops-v1</c>, SM-21).</summary>
/// <remarks>ROUTE: <c>IModelContainer.FeaturePatterns.Add(o3d_PointDrivenPattern=507)</c> →
/// <c>QI(IPointDrivenPattern)</c> → <c>AddInitialObjects</c> → <c>DrivenObjects</c> →
/// <c>OrientationType=ksOrientationSave</c> and <c>SaveInitialOrientation=true</c> → <c>Update()</c>.
/// Control points are either model points from <c>IModelContainer.Points3D</c> or one sketch with points.
/// The created points stay in the tree and are returned by reference. On failure the created points (and
/// the unbuilt pattern) are removed; what could not be removed is named in the refusal.
/// History: docs/decisions/part-ops.md#points-implemented</remarks>
public partial class Api5Session
{
    /// <summary>Two control points closer than this are the same point, mm.</summary>
    private const double PointDuplicateToleranceMm = 1e-6d;

    /// <summary>Array of part operations by points (SM-21).</summary>
    public PatternResult PatternPoints(PatternPointsCommand command)
    {
        ValidatePatternPoints(command);

        var document = RequireDocument(command.DocumentId);
        var part = document.PartNow();
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        var bodiesBefore = CountBodies(document);
        var holesBefore = ReadHoleAxes(part, command.ExpectedHoleRadiusMm, command.ExpectedHoleHeightMm);
        var patternsBefore = Api7Pattern.Count(container);
        var auxBefore = AuxCountsOf(document);

        RequirePatternOperationSources(document, command.SourceRefs);
        var sources7 = ResolvePatternSources(
            bridge, document, part, command.SourceRefs, PatternCopyKind.Operations);

        var createdPoints = new List<IPoint3D>();
        var createdCoordinates = new List<IReadOnlyList<double>>();
        object[] driven7;
        IReadOnlyList<IReadOnlyList<double>> controlPoints;
        var expectedDrivenObjects = 0;
        var pointSource = command.PointsMm is not null ? "model_points" : "sketch";

        if (command.PointsMm is { } requestedPoints)
        {
            ClearKompasResult(document);
            var (points, pointFailure) = Api7Pattern.TryCreatePoints(container, requestedPoints);
            createdPoints = points;
            createdCoordinates = requestedPoints.ToList();
            if (pointFailure is not null)
            {
                var rollback = RollBackPointPattern(
                    document, bridge, container, createdPoints, createdCoordinates,
                    pattern: null, patternName: null, auxBefore.Points, patternsBefore);
                var details = PointFailureSnapshot(
                    "point_creation_failed", pointFailure, command, pointSource,
                    createdPoints.Count, rollback);
                AddKompasFailure(details, ReadKompasFailure(document));
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Точки массива не созданы: " + pointFailure + ". " + RollbackText(rollback),
                    RetryPolicy.ReacquireContext,
                    partialEffects: rollback.AnyLeft,
                    details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
            }

            driven7 = createdPoints.Cast<object>().ToArray();
            controlPoints = requestedPoints;
            expectedDrivenObjects = createdPoints.Count;
        }
        else
        {
            var sketchTarget = RequireSketch(command.SketchRef!);
            if (!string.Equals(sketchTarget.Document.Id, document.Id, StringComparison.Ordinal))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Эскиз с точками принадлежит другому документу: признак не изменён.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["sketch_document_id"] = sketchTarget.Document.Id,
                    });
            }

            if (bridge.TransferTo7(sketchTarget.Sketch) is not ISketch sketch7)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Эскиз не перенесён в API7 как ISketch: признак не изменён.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?>
                    {
                        ["sketch_ref"] = command.SketchRef,
                        ["failure"] = bridge.BridgeFailure,
                    });
            }

            var (sketchPoints, sketchFailure) = Api7SketchEntities.ReadPoints3D(
                sketch7, Api7Pattern.MaxDrivenPoints);
            if (sketchFailure is not null)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Точки эскиза не прочитаны: " + sketchFailure + ". Признак не изменён.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?>
                    {
                        ["sketch_ref"] = command.SketchRef,
                        ["failure"] = sketchFailure,
                    });
            }

            if (sketchPoints is not { Count: > 0 })
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Эскиз не содержит ни одной точки: массив по точкам строить не из чего. Признак не изменён.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["sketch_ref"] = command.SketchRef });
            }

            ValidateDistinctPatternPoints(sketchPoints);
            controlPoints = sketchPoints;
            driven7 = new object[] { sketch7 };
            expectedDrivenObjects = 1;
        }

        ClearKompasResult(document);
        IPointDrivenPattern? pattern;
        string? failure;
        try
        {
            (pattern, failure) = Api7Pattern.TryCreatePointPattern(container, sources7, driven7);
        }
        catch (Exception ex) when (createdPoints.Count > 0)
        {
            throw NameCreatedPointsAfterFailure(document, createdPoints, null, ex);
        }

        if (pattern is null || failure is not null)
        {
            var patternName = SafeModelName(pattern);
            var rollback = RollBackPointPattern(
                document, bridge, container, createdPoints, createdCoordinates,
                pattern, patternName, auxBefore.Points, patternsBefore);
            var details = PointFailureSnapshot(
                "point_pattern_not_built", failure, command, pointSource,
                createdPoints.Count, rollback);
            details["pattern_left_in_tree"] = rollback.PatternLeft;
            details["pattern_owner"] = patternName;
            AddKompasFailure(details, ReadKompasFailure(document));
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Массив по точкам не построен: " + (failure ?? "фабрика не отдала объект")
                + ". " + RollbackText(rollback),
                RetryPolicy.ReacquireContext,
                partialEffects: rollback.AnyLeft,
                details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
        }

        try
        {
            RebuildApi7AndSettle(container, document);
            BumpRevision(document, "pattern.points");

            IReadOnlyList<ReferenceDto>? pointRefs = createdPoints.Count > 0
                ? RegisterPointRefs(document, createdPoints)
                : null;

            return FinishPattern(
                document,
                part,
                container,
                pattern,
                null,
                "points",
                bodiesBefore,
                holesBefore,
                command.ExpectedVolumeMm3,
                command.ExpectedBodyCount,
                command.ExpectedHoleCount,
                command.ExpectedHoleRadiusMm,
                command.ExpectedHoleHeightMm,
                command.ExpectedHoleCentersMm,
                Array.Empty<string>(),
                drivenPointRefs: pointRefs,
                expectedDrivenPoints: controlPoints,
                expectedDrivenObjectCount: expectedDrivenObjects);
        }
        catch (Exception ex) when (createdPoints.Count > 0)
        {
            throw NameCreatedPointsAfterFailure(
                document, createdPoints, SafeModelName(pattern), ex);
        }
    }

    /// <summary>The copied sources of an operation array are operations only.</summary>
    private void RequirePatternOperationSources(DocumentEntry document, IReadOnlyList<string> sourceRefs)
    {
        foreach (var reference in sourceRefs)
        {
            var stored = References.Require(reference, document.Id, document.Revision);
            if (!string.Equals(stored.Kind, "feature", StringComparison.Ordinal))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Источник массива — ОПЕРАЦИЯ (feature:-ссылка), а '{reference}' имеет вид " +
                    $"'{stored.Kind}'. Тела, эскизы и вспомогательная геометрия этим инструментом не " +
                    "копируются. Признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["reference"] = reference,
                        ["kind"] = stored.Kind,
                        ["expected_kind"] = "feature",
                    });
            }
        }
    }

    /// <summary>Refusals of the point pattern raised before any model object is created.</summary>
    internal static void ValidatePatternPoints(PatternPointsCommand command)
    {
        if (command.SourceRefs.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Массив по точкам без исходных операций не собирается: список source_refs пуст. " +
                "Признак не создавался.",
                RetryPolicy.Never);
        }

        var hasPoints = command.PointsMm is not null;
        var hasSketch = command.SketchRef is not null;
        if (hasPoints == hasSketch)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Источник точек задаётся РОВНО ОДНИМ полем: points_mm (модельные точки) или " +
                "sketch_ref (эскиз с точками). Оба поля или ни одного — отказ до обращения к КОМПАС. " +
                "Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["has_points_mm"] = hasPoints,
                    ["has_sketch_ref"] = hasSketch,
                });
        }

        if (hasSketch)
        {
            if (string.IsNullOrWhiteSpace(command.SketchRef))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "sketch_ref пуст: нужна ссылка на эскиз с точками. Признак не создавался.",
                    RetryPolicy.Never);
            }

            return;
        }

        var points = command.PointsMm!;
        if (points.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Список points_mm пуст: массив по точкам строить не из чего. Признак не создавался.",
                RetryPolicy.Never);
        }

        if (points.Count > Api7Pattern.MaxDrivenPoints)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Точек {points.Count} больше предела {Api7Pattern.MaxDrivenPoints}: каждая точка — " +
                "отдельный вызов COM, больший набор не измерялся. Отказ до создания первой точки.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["points"] = points.Count,
                    ["limit"] = Api7Pattern.MaxDrivenPoints,
                });
        }

        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            if (point is null || point.Count != 3)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Точка {index} обязана быть тройкой [x, y, z] в координатах модели. Признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["point_index"] = index });
            }

            if (point.Any(value => !double.IsFinite(value)))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Точка {index} содержит нечисловую или бесконечную координату: такая точка не " +
                    "имеет положения в модели. Признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["point_index"] = index });
            }
        }

        ValidateDistinctPatternPoints(points);
    }

    /// <summary>The same point twice cannot give two instances, for either point source.</summary>
    /// <remarks>INVARIANT: one duplicate rule serves points and table rows; the table passes its file
    /// line numbers so the refusal names the lines. History: docs/decisions/part-ops.md#table-implemented</remarks>
    internal static void ValidateDistinctPatternPoints(
        IReadOnlyList<IReadOnlyList<double>> points, IReadOnlyList<int>? lineNumbers = null)
    {
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            for (var previous = 0; previous < index; previous++)
            {
                var other = points[previous];
                if (Math.Abs(point[0] - other[0]) <= PointDuplicateToleranceMm
                    && Math.Abs(point[1] - other[1]) <= PointDuplicateToleranceMm
                    && Math.Abs(point[2] - other[2]) <= PointDuplicateToleranceMm)
                {
                    var details = new Dictionary<string, object?>
                    {
                        ["first_index"] = previous,
                        ["second_index"] = index,
                    };
                    var message = lineNumbers is not null
                        ? $"Строки {lineNumbers[previous]} и {lineNumbers[index]} совпадают: две точки в " +
                          "одном месте не задают двух разных экземпляров. Признак не создавался."
                        : $"Точки {previous} и {index} совпадают: две управляющие точки в одном месте " +
                          "не задают двух разных экземпляров. Признак не создавался.";
                    if (lineNumbers is not null)
                    {
                        details["first_line"] = lineNumbers[previous];
                        details["second_line"] = lineNumbers[index];
                    }

                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        message,
                        RetryPolicy.Never,
                        details: details);
                }
            }
        }
    }

    private IReadOnlyList<ReferenceDto> RegisterPointRefs(
        DocumentEntry document, IReadOnlyList<IPoint3D> points) => points.Select(point => ToDto(
            References.RegisterLive(
                "point", document.Id, document.Revision, point, ComIdentity.Of(point)),
            "pattern control point")).ToArray();

    /// <summary>A refusal after the points exist names them and keeps the original refusal.</summary>
    /// <remarks>INVARIANT: a created point that stayed in the tree is never left out of the refusal:
    /// the client needs its count and live references to delete it. History:
    /// docs/decisions/part-ops.md#points-implemented</remarks>
    private KompasContractException NameCreatedPointsAfterFailure(
        DocumentEntry document,
        IReadOnlyList<IPoint3D> createdPoints,
        string? patternName,
        Exception failure)
    {
        ReferenceDto? patternRef = null;
        if (!string.IsNullOrEmpty(patternName))
        {
            var entity = FindUniqueTreeEntity(document, patternName);
            if (entity is not null)
            {
                patternRef = ToDto(
                    References.Register("feature", document.Id, document.Revision, entity), patternName);
            }
        }

        var pointDetails = PointPatternLeftInTree(
            createdPoints.Count, RegisterPointRefs(document, createdPoints), patternName, patternRef);
        if (failure is KompasContractException contract)
        {
            var details = new Dictionary<string, object?>();
            if (contract.Details is not null)
            {
                foreach (var pair in contract.Details)
                {
                    details[pair.Key] = pair.Value;
                }
            }

            foreach (var pair in pointDetails.Details)
            {
                details[pair.Key] = pair.Value;
            }

            return new KompasContractException(
                contract.Code,
                contract.Message + pointDetails.MessageSuffix,
                contract.RetryPolicy,
                partialEffects: true,
                hresult: contract.Hresult,
                details: details);
        }

        var genericDetails = new Dictionary<string, object?>(pointDetails.Details)
        {
            ["exception_type"] = failure.GetType().Name,
        };
        return new KompasContractException(
            ErrorCodes.GeometryFailed,
            "Массив по точкам: операция после создания управляющих точек прервалась ("
            + failure.GetType().Name + ": " + failure.Message + ")." + pointDetails.MessageSuffix,
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: genericDetails);
    }

    /// <summary>Refusal details and text for control points the model kept after a failed call.</summary>
    /// <remarks>INVARIANT: the pattern built from the points is named FIRST, with its feature reference
    /// when it can be registered; the points follow. Deleting only the points leaves the broken pattern
    /// in the tree, which is why the order is part of the refusal. History:
    /// docs/decisions/part-ops.md#points-implemented</remarks>
    internal static (string MessageSuffix, Dictionary<string, object?> Details) PointPatternLeftInTree(
        int createdPointCount,
        IReadOnlyList<ReferenceDto> pointRefs,
        string? patternName,
        ReferenceDto? patternRef = null)
    {
        var referenceIds = string.Join(", ", pointRefs.Select(reference => reference.Id));
        var pointText = referenceIds.Length > 0
            ? " Ссылки: " + referenceIds + "."
            : " Ссылок на точки нет: удалить их по ссылкам нельзя.";
        var details = new Dictionary<string, object?>();
        var suffix = "";
        if (!string.IsNullOrEmpty(patternName))
        {
            var featureText = patternRef is not null
                ? " Ссылка признака: " + patternRef.Id + "."
                : " Ссылка признака не зарегистрирована: удалите признак до точек.";
            suffix += $" Массив «{patternName}» остался в дереве.{featureText} Сначала удалите признак " +
                "массива вызовом kompas_delete_feature, затем точки.";
            details["pattern_owner"] = patternName;
            details["pattern_left_in_tree"] = true;
            if (patternRef is not null)
            {
                details["pattern_ref"] = patternRef;
            }
        }

        suffix += $" Созданные инструментом модельные точки Points3D остались в дереве: "
            + $"{createdPointCount}.{pointText} Удалите их вызовом kompas_delete_feature по этим "
            + "ссылкам и повторите вызов.";
        details["created_points"] = createdPointCount;
        details["created_point_refs"] = pointRefs;
        details["created_points_left_in_tree"] = true;
        details["created_points_note"] = "Точки Points3D созданы инструментом и остались в дереве: "
            + createdPointCount + ". Удалите их по created_point_refs и повторите вызов.";
        return (suffix, details);
    }

    /// <summary>Remove the created points and the unbuilt pattern, reading what actually remained.</summary>
    private PointRollback RollBackPointPattern(
        DocumentEntry document,
        Api7Bridge bridge,
        IModelContainer container,
        IReadOnlyList<IPoint3D> createdPoints,
        IReadOnlyList<IReadOnlyList<double>> createdCoordinates,
        IPointDrivenPattern? pattern,
        string? patternName,
        int? pointsBefore,
        int? patternsBefore)
    {
        var problems = new List<string>();
        var changed = false;
        var patternDeleteReturned = false;

        if (pattern is not null || !string.IsNullOrEmpty(patternName))
        {
            var entity = FindUniqueTreeEntity(document, patternName);
            if (entity is not null)
            {
                try
                {
                    if (document.Document3D.DeleteObject(entity))
                    {
                        patternDeleteReturned = true;
                        changed = true;
                    }
                    else
                    {
                        problems.Add("DeleteObject(признак) вернул false");
                    }
                }
                catch (COMException ex)
                {
                    problems.Add("удаление признака прервалось: " + ex.Message);
                }
            }
            else if (pattern is not null)
            {
                try
                {
                    var target = bridge.TransferTo5(pattern) ?? (object)pattern;
                    if (document.Document3D.DeleteObject(target))
                    {
                        patternDeleteReturned = true;
                        changed = true;
                    }
                    else
                    {
                        problems.Add("DeleteObject(признак через API7) вернул false");
                    }
                }
                catch (COMException ex)
                {
                    problems.Add("удаление признака через API7 прервалось: " + ex.Message);
                }
            }
            else
            {
                problems.Add("признак не найден в дереве для удаления");
            }
        }

        var pointDeleted = new bool[createdPoints.Count];
        for (var index = 0; index < createdPoints.Count; index++)
        {
            try
            {
                var target = bridge.TransferTo5(createdPoints[index]) ?? (object)createdPoints[index];
                pointDeleted[index] = document.Document3D.DeleteObject(target);
                if (pointDeleted[index])
                {
                    changed = true;
                }
                else
                {
                    problems.Add($"DeleteObject(точка {index}) вернул false");
                }
            }
            catch (COMException ex)
            {
                problems.Add($"удаление точки {index} прервалось: {ex.Message}");
            }
        }

        if (changed)
        {
            SettleAfterMutation(document);
            BumpRevision(document, "pattern.points.rollback");
        }

        var remaining = new List<double[]>();
        var countsAfter = AuxCountsOf(document);
        if (pointsBefore is int expectedPoints && countsAfter.Points is int actualPoints)
        {
            if (actualPoints > expectedPoints)
            {
                for (var index = 0; index < createdCoordinates.Count; index++)
                {
                    if (!pointDeleted[index])
                    {
                        remaining.Add(PointArray(createdCoordinates[index]));
                    }
                }

                if (remaining.Count == 0)
                {
                    // The count says objects remained although every DeleteObject answered true:
                    // name all created points rather than claim a precise list that was not read.
                    remaining.AddRange(createdCoordinates.Select(PointArray));
                }
            }
        }
        else
        {
            for (var index = 0; index < createdCoordinates.Count; index++)
            {
                if (!pointDeleted[index])
                {
                    remaining.Add(PointArray(createdCoordinates[index]));
                }
            }
        }

        var patternLeft = false;
        if (pattern is not null || !string.IsNullOrEmpty(patternName))
        {
            if (patternsBefore is int before && Api7Pattern.Count(container) is int after)
            {
                patternLeft = after > before;
            }
            else
            {
                patternLeft = !patternDeleteReturned;
            }
        }

        return new PointRollback(createdPoints.Count, remaining, patternLeft, problems);
    }

    private static Dictionary<string, object?> PointFailureSnapshot(
        string code,
        string? failure,
        PatternPointsCommand command,
        string pointSource,
        int createdPoints,
        PointRollback rollback) => new()
    {
        ["code"] = code,
        ["api7_failure"] = failure,
        ["point_source"] = pointSource,
        ["source_refs"] = command.SourceRefs.Count,
        ["points_requested"] = command.PointsMm?.Count,
        ["sketch_ref"] = command.SketchRef,
        ["created_points"] = createdPoints,
        ["remaining_points"] = rollback.RemainingPoints,
        ["remaining_points_count"] = rollback.RemainingPoints.Count,
        ["pattern_left_in_tree"] = rollback.PatternLeft,
        ["rollback_problems"] = rollback.Problems,
        ["partial_effects"] = rollback.AnyLeft,
    };

    private static string RollbackText(PointRollback rollback)
    {
        if (!rollback.AnyLeft)
        {
            return "Созданные инструментом точки и признак удалены: модель не изменилась.";
        }

        var parts = new List<string>();
        if (rollback.PatternLeft)
        {
            parts.Add("признак остался в дереве");
        }

        if (rollback.RemainingPoints.Count > 0)
        {
            parts.Add($"не удалены точки ({rollback.RemainingPoints.Count}): " +
                string.Join("; ", rollback.RemainingPoints.Select(point =>
                    $"({string.Join(", ", point)})")));
        }

        if (rollback.Problems.Count > 0)
        {
            parts.Add("ошибки удаления: " + string.Join("; ", rollback.Problems));
        }

        return "Не всё созданное удалено: " + string.Join("; ", parts) + ".";
    }

    private static double[] PointArray(IReadOnlyList<double> values) =>
        [values[0], values[1], values[2]];

    private sealed record PointRollback(
        int CreatedPoints,
        IReadOnlyList<double[]> RemainingPoints,
        bool PatternLeft,
        IReadOnlyList<string> Problems)
    {
        public bool AnyLeft => RemainingPoints.Count > 0 || PatternLeft || Problems.Count > 0;
    }
}
