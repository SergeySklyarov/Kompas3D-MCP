using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;

namespace KompasMcp.Api5Adapter;

/// <summary>One retry after a fillet lands on another edge or face, or the kernel refuses the rebuild.</summary>
/// <remarks>MEASURED: a correct face after Update() can move on the next document rebuild; the cause
/// is not isolated. The retry deletes the failed feature, proves the pre-call state is restored and
/// builds once more from geometry found anew. History: docs/decisions/part-ops.md#transferred-geometry</remarks>
public partial class Api5Session
{
    /// <summary>Full fillet from three face groups (one face each, same body, valid chain).</summary>
    public FullFilletResult FullFillet(FullFilletCommand command)
    {
        try
        {
            return FullFilletOnce(command);
        }
        catch (KompasContractException first) when (IsRetryableFullFillet(first, out var snapshot))
        {
            if (!TryPrepareFullFilletRetry(command, first, snapshot!, out var retryCommand, out var firstCode))
            {
                throw;
            }

            try
            {
                var result = FullFilletOnce(retryCommand);
                var warning = FilletRetryWarning(firstCode, first.Message, "построено");
                Warn?.Invoke(warning);
                return result with { Warnings = AppendWarning(result.Warnings, warning) };
            }
            catch (KompasContractException second)
            {
                throw WithSecondAttemptFailure(second, firstCode, first.Message);
            }
        }
    }

    private FilletResult FilletVariableRadiusWithRetry(FilletCommand command)
    {
        try
        {
            return FilletVariableRadius(command);
        }
        catch (KompasContractException first) when (IsRetryableVariableRadius(first, out var snapshot))
        {
            if (!TryPrepareVariableRadiusRetry(command, first, snapshot!, out var retryCommand,
                    out var firstCode))
            {
                throw;
            }

            try
            {
                var result = FilletVariableRadius(retryCommand);
                var warning = FilletRetryWarning(firstCode, first.Message, "построено");
                Warn?.Invoke(warning);
                return result with { Warnings = AppendWarning(result.Warnings, warning) };
            }
            catch (KompasContractException second)
            {
                throw WithSecondAttemptFailure(second, firstCode, first.Message);
            }
        }
    }

    internal static bool IsRetryableFullFillet(KompasContractException refusal,
        out IReadOnlyDictionary<string, object?>? snapshot)
    {
        snapshot = SnapshotOf(refusal);
        if (snapshot is null || refusal.Code != ErrorCodes.GeometryFailed)
        {
            return false;
        }

        var code = SnapshotString(refusal.Details, "code");
        return code is "feature_error" or "full_fillet_on_other_face";
    }

    internal static bool IsRetryableVariableRadius(KompasContractException refusal,
        out IReadOnlyDictionary<string, object?>? snapshot)
    {
        snapshot = SnapshotOf(refusal);
        return snapshot is not null && refusal.Code == ErrorCodes.GeometryFailed
               && SnapshotString(refusal.Details, "code") == "fillet_on_other_edge";
    }

    private static IReadOnlyDictionary<string, object?>? SnapshotOf(KompasContractException refusal) =>
        refusal.Details is not null && refusal.Details.TryGetValue("failure_snapshot", out var raw)
        && raw is IReadOnlyDictionary<string, object?> snapshot
            ? snapshot
            : null;

    private bool TryPrepareVariableRadiusRetry(FilletCommand command, KompasContractException first,
        IReadOnlyDictionary<string, object?> snapshot, out FilletCommand retryCommand, out string firstCode)
    {
        retryCommand = command;
        firstCode = SnapshotString(first.Details, "code") ?? "fillet_on_other_edge";

        // LIMIT: a call that created model points is not retried: their removal was not proved, so
        // the first refusal stands as before.
        var points = SnapshotStrings(snapshot, "created_point_refs");
        if (points is null || points.Length != 0)
        {
            return false;
        }

        var start = SnapshotVector(snapshot, "requested_edge_start_mm");
        var end = SnapshotVector(snapshot, "requested_edge_end_mm");
        var featureRef = SnapshotString(snapshot, "feature_ref");
        var volumeBefore = SnapshotDouble(snapshot, "volume_before_mm3");
        var faceCountBefore = SnapshotInt(snapshot, "face_count_before");
        var bodiesBefore = SnapshotInt(snapshot, "bodies_before");
        if (start is null || end is null || featureRef is null || volumeBefore is null
            || faceCountBefore is null || bodiesBefore is null
            || !References.TryGet(featureRef, out var featureAnchor) || featureAnchor is null)
        {
            return false;
        }

        // INVARIANT: the edge reference is a topology handle and is dropped on the revision bump of
        // the first attempt; the feature reference survives it and names the document.
        var document = RequireDocument(featureAnchor.DocumentId);
        if (!TryDeleteAndProveRestored(document, first, featureRef, volumeBefore.Value,
                faceCountBefore.Value, bodiesBefore.Value, out _))
        {
            return false;
        }

        var edge = FindStraightEdge(document, start, end);
        if (edge is null)
        {
            throw RetryNotRestored(first, "запрошенное ребро не найдено по геометрии после возврата");
        }

        var edgeReference = References.Register("edge", document.Id, document.Revision, edge);
        retryCommand = command with
        {
            EdgeRefs = new[] { edgeReference.Id },
            ExpectedRevision = document.Revision,
        };
        return true;
    }

    private bool TryPrepareFullFilletRetry(FullFilletCommand command, KompasContractException first,
        IReadOnlyDictionary<string, object?> snapshot, out FullFilletCommand retryCommand,
        out string firstCode)
    {
        retryCommand = command;
        firstCode = SnapshotString(first.Details, "code") ?? FeatureErrorRule.DetailCode;
        var featureRef = SnapshotString(snapshot, "feature_ref");
        var volumeBefore = SnapshotDouble(snapshot, "volume_before_mm3");
        var faceCountBefore = SnapshotInt(snapshot, "face_count_before");
        var bodiesBefore = SnapshotInt(snapshot, "bodies_before");
        var planes = SnapshotPlanes(snapshot);
        if (featureRef is null || volumeBefore is null || faceCountBefore is null || bodiesBefore is null
            || planes is null || planes.Count != 3)
        {
            return false;
        }

        var document = RequireDocument(command.DocumentId);
        if (!TryDeleteAndProveRestored(document, first, featureRef, volumeBefore.Value,
                faceCountBefore.Value, bodiesBefore.Value, out _))
        {
            return false;
        }

        var faces = FindRequestedFaces(document, planes);
        if (faces is null)
        {
            throw RetryNotRestored(first, "запрошенные грани не найдены однозначно по плоскостям и площадям");
        }

        var refs = faces.Select(face => References.Register("face", document.Id, document.Revision, face).Id)
            .ToArray();
        retryCommand = command with
        {
            Side1FaceRefs = new[] { refs[0] },
            Side2FaceRefs = new[] { refs[1] },
            CenterFaceRefs = new[] { refs[2] },
            ExpectedRevision = document.Revision,
        };
        return true;
    }

    private bool TryDeleteAndProveRestored(DocumentEntry document, KompasContractException first,
        string featureRef, double volumeBefore, int faceCountBefore, int bodiesBefore,
        out DeleteFeatureResult deleted)
    {
        var treeBeforeDelete = FeatureTreeElements(document).Select(element => element.Name).ToList();
        try
        {
            deleted = DeleteFeature(new DeleteFeatureCommand
            {
                FeatureRef = featureRef,
                ConfirmDependents = false,
                ExpectedRevision = document.Revision,
            });
        }
        catch (KompasContractException)
        {
            deleted = null!;
            return false;
        }

        var treeAfterDelete = FeatureTreeElements(document).Select(element => element.Name).ToList();
        var removedOne = deleted.Deleted && deleted.RemovedObjects.Count == 1
                         && string.Equals(deleted.RemovedObjects[0], deleted.FeatureName,
                             StringComparison.Ordinal);
        var expectedTree = RemoveOne(treeBeforeDelete, deleted.FeatureName);
        var treeRestored = expectedTree is not null && expectedTree.SequenceEqual(treeAfterDelete);
        var volumeAfter = ReadVolume(document);
        var facesAfter = ReadBodyFaceOccurrences(document).Count;
        var bodiesAfter = CountBodies(document);
        var volumeRestored = volumeAfter is double now
                             && Math.Abs(now - volumeBefore) <= DeclaredExpectation.Tolerance(volumeBefore);
        var restored = removedOne && treeRestored && volumeRestored && facesAfter == faceCountBefore
                       && bodiesAfter == bodiesBefore;
        if (restored)
        {
            return true;
        }

        throw RetryNotRestored(first,
            "после удаления признака модель не совпала с исходной: объём "
            + Formatted(volumeBefore) + "→" + Formatted(volumeAfter) + ", граней "
            + faceCountBefore.ToString(CultureInfo.InvariantCulture) + "→"
            + facesAfter.ToString(CultureInfo.InvariantCulture) + ", тел "
            + bodiesBefore.ToString(CultureInfo.InvariantCulture) + "→"
            + bodiesAfter.ToString(CultureInfo.InvariantCulture) + ", удалено ["
            + string.Join(", ", deleted.RemovedObjects) + "], дерево восстановлено="
            + treeRestored.ToString().ToLowerInvariant());
    }

    private KompasContractException RetryNotRestored(KompasContractException first, string detail) =>
        new(ErrorCodes.GeometryFailed,
            "Скругление: первая попытка закончилась " + (SnapshotString(first.Details, "code") ?? first.Code)
            + ". Признак удалён, но возврат модели к исходному состоянию НЕ подтверждён: " + detail
            + ". Повторная попытка не выполнялась.",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["code"] = "fillet_retry_not_restored",
                ["attempts"] = 1,
                ["first_attempt"] = new Dictionary<string, object?>
                {
                    ["code"] = SnapshotString(first.Details, "code"),
                    ["message"] = first.Message,
                },
                ["restoration"] = detail,
            });

    internal static KompasContractException WithSecondAttemptFailure(KompasContractException second,
        string firstCode, string firstMessage)
    {
        var details = second.Details is null
            ? new Dictionary<string, object?>()
            : new Dictionary<string, object?>(second.Details);
        details["attempts"] = 2;
        details["first_attempt"] = new Dictionary<string, object?>
        {
            ["code"] = firstCode,
            ["message"] = firstMessage,
            ["outcome"] = "признак удалён, возврат модели подтверждён; выполнена вторая попытка",
        };
        if (second.Details is not null && second.Details.TryGetValue("failure_snapshot", out var raw)
            && raw is IReadOnlyDictionary<string, object?> snapshot)
        {
            var copy = new Dictionary<string, object?>(snapshot)
            {
                ["attempts"] = 2,
                ["first_attempt_code"] = firstCode,
            };
            details["failure_snapshot"] = copy;
        }

        return new KompasContractException(
            second.Code,
            second.Message + " Попыток было две: первая закончилась " + firstCode
            + " (" + Shorten(firstMessage) + "), признак удалён, возврат модели подтверждён; вторая — "
            + second.Code + ".",
            second.RetryPolicy,
            second.PartialEffects,
            second.Hresult,
            details);
    }

    private static string FilletRetryWarning(string firstCode, string firstMessage, string outcome) =>
        "fillet_retry: попыток 2; первая попытка — " + firstCode + " (" + Shorten(firstMessage)
        + "); признак удалён, возврат модели подтверждён; вторая попытка — " + outcome + ".";

    private static string Shorten(string message) =>
        message.Length <= 240 ? message : message[..240] + "…";

    private static string[] AppendWarning(IReadOnlyList<string>? warnings, string warning) =>
        (warnings ?? Array.Empty<string>()).Append(warning).ToArray();

    private static string? SnapshotString(IReadOnlyDictionary<string, object?>? details, string key) =>
        details is not null && details.TryGetValue(key, out var raw) ? raw as string : null;

    private static double? SnapshotDouble(IReadOnlyDictionary<string, object?> snapshot, string key) =>
        snapshot.TryGetValue(key, out var raw)
            ? raw as double? ?? (raw is int value ? value : null)
            : null;

    private static int? SnapshotInt(IReadOnlyDictionary<string, object?> snapshot, string key) =>
        snapshot.TryGetValue(key, out var raw)
            ? raw as int? ?? (raw is long value ? (int)value : null)
            : null;

    private static string[]? SnapshotStrings(IReadOnlyDictionary<string, object?> snapshot, string key) =>
        snapshot.TryGetValue(key, out var raw)
            ? raw as string[] ?? (raw as IEnumerable<string>)?.ToArray()
            : null;

    private static double[]? SnapshotVector(IReadOnlyDictionary<string, object?> snapshot, string key) =>
        snapshot.TryGetValue(key, out var raw) && raw is IEnumerable<double> values
            ? values.ToArray()
            : null;

    internal static List<(string Role, double[] Point, double[] Normal, double Area)>? SnapshotPlanes(
        IReadOnlyDictionary<string, object?> snapshot)
    {
        if (!snapshot.TryGetValue("planes", out var raw) || raw is not IEnumerable<object?> rows)
        {
            return null;
        }

        var planes = new List<(string, double[], double[], double)>();
        foreach (var row in rows)
        {
            if (row is not IReadOnlyDictionary<string, object?> map
                || map.TryGetValue("role", out var role) is false || role is not string roleName
                || map.TryGetValue("plane_point_mm", out var pointRaw) is false
                || pointRaw is not IEnumerable<double> point
                || map.TryGetValue("plane_normal", out var normalRaw) is false
                || normalRaw is not IEnumerable<double> normal
                || map.TryGetValue("area_mm2", out var areaRaw) is false
                || areaRaw is not double area)
            {
                return null;
            }

            planes.Add((roleName, point.ToArray(), normal.ToArray(), area));
        }

        return planes;
    }

    private static ksEdgeDefinition? FindStraightEdge(DocumentEntry document, double[] start, double[] end)
    {
        var found = new List<ksEdgeDefinition>();
        foreach (var edge in BodyEdges(document))
        {
            if (!edge.IsLineSeg())
            {
                continue;
            }

            var (a, b) = EdgeEndpoints(edge);
            if (a is null || b is null)
            {
                continue;
            }

            if ((NearPoint(a, start) && NearPoint(b, end)) || (NearPoint(a, end) && NearPoint(b, start)))
            {
                found.Add(edge);
            }
        }

        return found.Count == 1 ? found[0] : null;
    }

    private List<ksFaceDefinition>? FindRequestedFaces(DocumentEntry document,
        IReadOnlyList<(string Role, double[] Point, double[] Normal, double Area)> planes)
    {
        var faces = ReadBodyFaceOccurrences(document);
        var chosen = new List<BodyFaceOccurrence>();
        foreach (var expected in planes)
        {
            var matches = faces.Where(face => SamePlaneAndArea(face.Face, expected.Point, expected.Normal,
                expected.Area)).ToList();
            if (matches.Count != 1)
            {
                return null;
            }

            chosen.Add(matches[0]);
        }

        if (chosen.Select(face => face.Identity).Distinct(StringComparer.Ordinal).Count() != chosen.Count
            || chosen.Select(face => face.BodyIndex).Distinct().Count() != 1)
        {
            return null;
        }

        return chosen.Select(face => face.Face).ToList();
    }

    private static bool SamePlaneAndArea(ksFaceDefinition face, double[] point, double[] normal, double area)
    {
        if (PlanarPlacementOf(face) is not { } placement
            || !EdgeSurfaceMatch.Unit(normal, out var unit)
            || placement.Point.Count < 3 || placement.Normal.Count < 3)
        {
            return false;
        }

        var dot = Math.Abs(unit[0] * placement.Normal[0] + unit[1] * placement.Normal[1]
                           + unit[2] * placement.Normal[2]);
        var distance = Math.Abs(unit[0] * (placement.Point[0] - point[0])
                                + unit[1] * (placement.Point[1] - point[1])
                                + unit[2] * (placement.Point[2] - point[2]));
        return dot >= 1d - 1e-6 && distance <= 1e-3
               && Math.Abs(placement.AreaMm2 - area) <= Math.Max(1e-3, 1e-6 * Math.Abs(area));
    }

    private static bool NearPoint(double[] left, double[] right) =>
        left.Length == right.Length
        && left.Zip(right, (a, b) => Math.Abs(a - b) <= 1e-4).All(ok => ok);

    internal static List<string>? RemoveOne(List<string> names, string name)
    {
        var index = names.IndexOf(name);
        if (index < 0)
        {
            return null;
        }

        var copy = new List<string>(names);
        copy.RemoveAt(index);
        return copy;
    }

    private static string Formatted(double? value) =>
        value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "не прочитано";
}
