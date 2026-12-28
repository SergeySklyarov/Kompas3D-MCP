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

    /// <summary>One shared retry for the ordinary fillet and both chamfer routes.</summary>
    /// <remarks>INVARIANT: the retry happens only after a refusal that names the created feature and
    /// carries the pre-call snapshot; the model is not touched when the snapshot cannot prove that every
    /// requested edge is a straight, fully read segment. The second call uses edge references found anew.
    /// History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
    private TResult EdgeOperationWithRetry<TCommand, TResult>(
        TCommand command,
        Func<TCommand, TResult> once,
        Func<TResult, string, TResult> appendWarning,
        Func<TCommand, string[], long, TCommand> withRetryRefs,
        int expectedEdgeCount,
        string[] retryableCodes,
        string operation,
        string warningPrefix,
        string notRestoredCode)
    {
        try
        {
            return once(command);
        }
        catch (KompasContractException first)
        {
            if (!TryReadEdgeRetryPlan(first, retryableCodes, expectedEdgeCount, out var plan))
            {
                throw;
            }

            if (!TryPrepareEdgeRetry(first, plan!, operation, notRestoredCode, out var edgeRefs,
                    out var revision))
            {
                throw;
            }

            var retryCommand = withRetryRefs(command, edgeRefs, revision);
            try
            {
                var result = once(retryCommand);
                var warning = EdgeRetryWarning(warningPrefix, plan!.FirstCode, first.Message, "построено",
                    BodySnapshotSummary(first));
                Warn?.Invoke(warning);
                return appendWarning(result, warning);
            }
            catch (KompasContractException second)
            {
                throw WithSecondAttemptFailure(second, plan!.FirstCode, first.Message);
            }
        }
    }

    private static FilletResult AppendFilletWarning(FilletResult result, string warning) =>
        result with { Warnings = AppendWarning(result.Warnings, warning) };

    private static ChamferResult AppendChamferWarning(ChamferResult result, string warning) =>
        result with { Warnings = AppendWarning(result.Warnings, warning) };

    /// <summary>One requested edge as the pre-call snapshot carries it.</summary>
    internal sealed record RequestedEdgeSnapshot(string Reference, double[] Start, double[] End, bool Straight);

    /// <summary>One body's volume and face count as one snapshot read them.</summary>
    /// <remarks>INVARIANT: a body states its own volume and face count; an unread value stays null and
    /// blocks the retry instead of borrowing the main body's numbers.
    /// History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
    internal sealed record EdgeBodyState(int Index, double? VolumeMm3, int? FaceCount);

    /// <summary>What the first refusal permits: the feature to remove, the pre-call state and the edges.</summary>
    internal sealed record EdgeRetryPlan(
        string FeatureRef,
        double VolumeBefore,
        int FaceCountBefore,
        int BodiesBefore,
        IReadOnlyList<RequestedEdgeSnapshot> Edges,
        string FirstCode,
        IReadOnlyList<EdgeBodyState>? BodyStates = null);

    /// <summary>Whether the refusal is one of the allowed codes and its snapshot carries a complete plan.</summary>
    /// <remarks>LIMIT: a refusal without a named feature, without the pre-call state or with any curved
    /// or unread requested edge is not retried; the first refusal stands and the model is not touched.</remarks>
    internal static bool TryReadEdgeRetryPlan(
        KompasContractException refusal,
        string[] retryableCodes,
        int expectedEdgeCount,
        out EdgeRetryPlan? plan)
    {
        plan = null;
        if (refusal.Code != ErrorCodes.GeometryFailed || expectedEdgeCount <= 0)
        {
            return false;
        }

        var details = refusal.Details;
        var code = SnapshotString(details, "code");
        if (code is null || retryableCodes is null
            || !retryableCodes.Contains(code, StringComparer.Ordinal))
        {
            return false;
        }

        var snapshot = SnapshotOf(refusal);
        if (snapshot is null)
        {
            return false;
        }

        // INVARIANT: only a created feature named by reference can be deleted and proved restored; a
        // refusal that does not name it has nothing to remove.
        var featureRef = SnapshotString(details, "feature_ref");
        var volumeBefore = SnapshotDouble(snapshot, "volume_before_mm3");
        var faceCountBefore = SnapshotInt(snapshot, "face_count_before");
        var bodiesBefore = SnapshotInt(snapshot, "bodies_before");
        var edges = SnapshotRequestedEdges(snapshot);
        if (string.IsNullOrEmpty(featureRef) || volumeBefore is null || faceCountBefore is null
            || bodiesBefore is null || bodiesBefore <= 0 || edges is null
            || edges.Count != expectedEdgeCount || edges.Any(edge => !edge.Straight))
        {
            return false;
        }

        // INVARIANT: with more than one body the plan needs every body's own volume and face count; an
        // unread body leaves the first refusal in place and the model untouched.
        IReadOnlyList<EdgeBodyState>? bodyStates = null;
        if (bodiesBefore > 1)
        {
            bodyStates = SnapshotBodyStates(snapshot);
            if (bodyStates is null || !BodyStatesComplete(bodyStates, bodiesBefore.Value))
            {
                return false;
            }
        }

        plan = new EdgeRetryPlan(featureRef, volumeBefore.Value, faceCountBefore.Value,
            bodiesBefore.Value, edges, code, bodyStates);
        return true;
    }

    /// <summary>The per-body rows of a refusal snapshot; before and after come from one reader.</summary>
    internal static List<object?> BodySnapshotRows(
        IReadOnlyList<EdgeBodyState> before,
        IReadOnlyList<EdgeBodyState>? after)
    {
        var afterByIndex = new Dictionary<int, EdgeBodyState>();
        foreach (var state in after ?? Array.Empty<EdgeBodyState>())
        {
            afterByIndex[state.Index] = state;
        }

        var rows = new List<object?>();
        foreach (var state in before)
        {
            afterByIndex.TryGetValue(state.Index, out var now);
            rows.Add(BodySnapshotRow(state.Index, state.VolumeMm3, state.FaceCount,
                now?.VolumeMm3, now?.FaceCount));
        }

        foreach (var state in after ?? Array.Empty<EdgeBodyState>())
        {
            if (before.All(b => b.Index != state.Index))
            {
                rows.Add(BodySnapshotRow(state.Index, null, null, state.VolumeMm3, state.FaceCount));
            }
        }

        return rows;
    }

    private static object BodySnapshotRow(int index, double? volumeBefore, int? facesBefore,
        double? volumeAfter, int? facesAfter) =>
        new Dictionary<string, object?>
        {
            ["body_index"] = index,
            ["volume_before_mm3"] = volumeBefore,
            ["volume_after_mm3"] = volumeAfter,
            ["face_count_before"] = facesBefore,
            ["face_count_after"] = facesAfter,
        };

    private static List<EdgeBodyState>? SnapshotBodyStates(
        IReadOnlyDictionary<string, object?> snapshot)
    {
        if (!snapshot.TryGetValue("bodies", out var raw) || raw is not IEnumerable<object?> rows)
        {
            return null;
        }

        var states = new List<EdgeBodyState>();
        foreach (var row in rows)
        {
            if (row is not IReadOnlyDictionary<string, object?> map
                || SnapshotInt(map, "body_index") is not int index)
            {
                return null;
            }

            states.Add(new EdgeBodyState(index,
                SnapshotDouble(map, "volume_before_mm3"),
                SnapshotInt(map, "face_count_before")));
        }

        return states;
    }

    /// <summary>Every body is present once by index and carries both of its numbers.</summary>
    internal static bool BodyStatesComplete(IReadOnlyList<EdgeBodyState> states, int expectedCount)
    {
        if (states.Count != expectedCount || expectedCount <= 0)
        {
            return false;
        }

        var seen = new bool[expectedCount];
        foreach (var state in states)
        {
            if (state.Index < 0 || state.Index >= expectedCount || seen[state.Index]
                || state.VolumeMm3 is null || state.FaceCount is null)
            {
                return false;
            }

            seen[state.Index] = true;
        }

        return true;
    }

    /// <summary>Reads the volume and face count of every body through one reader.</summary>
    private static List<EdgeBodyState>? ReadEdgeBodyStates(DocumentEntry document)
    {
        try
        {
            if (document.Kind != DocumentKind.Part
                || document.PartNow().BodyCollection() is not ksBodyCollection bodies)
            {
                return null;
            }

            bodies.refresh();
            var states = new List<EdgeBodyState>(bodies.GetCount());
            for (var i = 0; i < bodies.GetCount(); i++)
            {
                var body = AsInterface<ksBody>(bodies.GetByIndex(i));
                if (body is null)
                {
                    states.Add(new EdgeBodyState(i, null, null));
                    continue;
                }

                var volume = MassProperties(body, (uint)KompasUnits.MassMmKg)?.v;
                var faceCount = FaceCountOf(body);
                states.Add(new EdgeBodyState(i, volume, faceCount < 0 ? null : faceCount));
            }

            return states;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static List<RequestedEdgeSnapshot>? SnapshotRequestedEdges(
        IReadOnlyDictionary<string, object?> snapshot)
    {
        if (!snapshot.TryGetValue("requested_edges", out var raw) || raw is not IEnumerable<object?> rows)
        {
            return null;
        }

        var edges = new List<RequestedEdgeSnapshot>();
        foreach (var row in rows)
        {
            if (row is not IReadOnlyDictionary<string, object?> map
                || SnapshotString(map, "edge_ref") is not string reference
                || SnapshotVector(map, "start_mm") is not { Length: 3 } start
                || SnapshotVector(map, "end_mm") is not { Length: 3 } end
                || !TrySnapshotBool(map, "straight", out var straight))
            {
                return null;
            }

            edges.Add(new RequestedEdgeSnapshot(reference, start, end, straight));
        }

        return edges;
    }

    private bool TryPrepareEdgeRetry(KompasContractException first, EdgeRetryPlan plan,
        string operation, string notRestoredCode, out string[] edgeRefs, out long revision)
    {
        edgeRefs = Array.Empty<string>();
        revision = 0;
        if (!References.TryGet(plan.FeatureRef, out var anchor) || anchor is null
            || !string.Equals(anchor.Kind, "feature", StringComparison.Ordinal))
        {
            return false;
        }

        var document = RequireDocument(anchor.DocumentId);
        if (!TryDeleteAndProveRestored(document, first, plan.FeatureRef, plan.VolumeBefore,
                plan.FaceCountBefore, plan.BodiesBefore, operation, notRestoredCode, mainBodyFaces: true,
                plan.BodyStates, out _))
        {
            return false;
        }

        var found = FindRequestedStraightEdges(document, plan.Edges);
        if (found is null)
        {
            throw RetryNotRestored(first, operation, notRestoredCode,
                "не каждое запрошенное ребро найдено однозначно по геометрии после возврата");
        }

        edgeRefs = found.Select(edge => References.Register("edge", document.Id, document.Revision, edge).Id)
            .ToArray();
        revision = document.Revision;
        return true;
    }

    internal sealed record EdgeSegment(double[] Start, double[] End);

    /// <summary>Indexes of the unique candidate for every requested segment, in the requested order;
    /// null when any requested segment matches zero or several candidates.</summary>
    internal static int[]? MatchUniqueEdges(
        IReadOnlyList<EdgeSegment> candidates,
        IReadOnlyList<EdgeSegment> requested)
    {
        var chosen = new int[requested.Count];
        for (var i = 0; i < requested.Count; i++)
        {
            var matches = new List<int>();
            for (var candidate = 0; candidate < candidates.Count; candidate++)
            {
                if (SameSegment(candidates[candidate], requested[i]))
                {
                    matches.Add(candidate);
                }
            }

            if (matches.Count != 1)
            {
                return null;
            }

            chosen[i] = matches[0];
        }

        return chosen;
    }

    private static bool SameSegment(EdgeSegment left, EdgeSegment right) =>
        (NearPoint(left.Start, right.Start) && NearPoint(left.End, right.End))
        || (NearPoint(left.Start, right.End) && NearPoint(left.End, right.Start));

    private static List<ksEdgeDefinition>? FindRequestedStraightEdges(
        DocumentEntry document,
        IReadOnlyList<RequestedEdgeSnapshot> requested)
    {
        var candidates = new List<ksEdgeDefinition>();
        var segments = new List<EdgeSegment>();
        foreach (var edge in AllBodyEdges(document))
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

            candidates.Add(edge);
            segments.Add(new EdgeSegment(a, b));
        }

        var wanted = requested.Select(edge => new EdgeSegment(edge.Start, edge.End)).ToList();
        var matching = MatchUniqueEdges(segments, wanted);
        return matching is null
            ? null
            : matching.Select(index => candidates[index]).ToList();
    }

    /// <summary>Every edge of every body once, deduplicated by COM identity.</summary>
    /// <remarks>INVARIANT: matching a requested edge looks at all bodies, so an edge of a non-main body
    /// is found; coincident edges of two bodies stay two candidates and are refused as ambiguous.
    /// History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
    private static List<ksEdgeDefinition> AllBodyEdges(DocumentEntry document)
    {
        var edges = new List<ksEdgeDefinition>();
        if (document.Kind != DocumentKind.Part)
        {
            return edges;
        }

        try
        {
            if (document.PartNow().BodyCollection() is not ksBodyCollection bodies)
            {
                return edges;
            }

            bodies.refresh();
            var seen = new HashSet<IntPtr>();
            for (var b = 0; b < bodies.GetCount(); b++)
            {
                if (AsInterface<ksBody>(bodies.GetByIndex(b)) is not ksBody body
                    || body.FaceCollection() is not ksFaceCollection faces)
                {
                    continue;
                }

                for (var f = 0; f < faces.GetCount(); f++)
                {
                    try
                    {
                        if (AsInterface<ksFaceDefinition>(faces.GetByIndex(f)) is not ksFaceDefinition face
                            || face.EdgeCollection() is not ksEdgeCollection collection)
                        {
                            continue;
                        }

                        for (var e = 0; e < collection.GetCount(); e++)
                        {
                            if (AsInterface<ksEdgeDefinition>(collection.GetByIndex(e))
                                is not ksEdgeDefinition edge)
                            {
                                continue;
                            }

                            var pointer = Marshal.GetIUnknownForObject(edge);
                            var alreadySeen = !seen.Add(pointer);
                            Marshal.Release(pointer);
                            if (!alreadySeen)
                            {
                                edges.Add(edge);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException)
                    {
                        // A face whose edge collection did not read contributes nothing.
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // A body collection that did not read leaves the edges already found.
        }

        return edges;
    }

    /// <summary>The state read before Create(), kept for the refusal snapshot and the retry plan.</summary>
    /// <remarks><c>Bodies</c> is null when the snapshot read only the main body; with more than one body
    /// it carries every body's own volume and face count.
    /// History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
    internal sealed record EdgeOperationSnapshot(
        long Revision,
        double? VolumeMm3,
        int? FaceCount,
        int? BodyCount,
        IReadOnlyList<RequestedEdgeLine> Edges,
        IReadOnlyList<EdgeBodyState>? Bodies = null);

    /// <summary>The refusal snapshot: pre-call state, current state and the requested edges.</summary>
    /// <remarks>INVARIANT: every value marked "before" was read before Create(); the snapshot is built
    /// at the refusal, after the rebuild, so the failure frequency is unchanged. Before and after use
    /// the SAME reader and the SAME set of bodies: one body keeps the main-body count on both sides.
    /// History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
    private Dictionary<string, object?> EdgeFailureSnapshot(
        string code,
        string? featureRef,
        string? featureName,
        EdgeOperationSnapshot before,
        DocumentEntry document,
        IReadOnlyDictionary<string, object?>? extra = null)
    {
        var volumeAfter = ReadVolume(document);
        var faceCountAfter = CountFaces(document);
        var bodiesAfter = CountBodies(document);
        var bodyStatesAfter = before.BodyCount > 1 ? ReadEdgeBodyStates(document) : null;
        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["feature_ref"] = featureRef,
            ["feature_name"] = featureName,
            ["volume_before_mm3"] = before.VolumeMm3,
            ["volume_after_mm3"] = volumeAfter,
            ["face_count_before"] = before.FaceCount,
            ["face_count_after"] = faceCountAfter,
            ["bodies_before"] = before.BodyCount,
            ["bodies_after"] = bodiesAfter,
            ["requested_edges"] = before.Edges.Select(edge => (object?)new Dictionary<string, object?>
            {
                ["edge_ref"] = edge.Reference,
                ["start_mm"] = edge.Start,
                ["end_mm"] = edge.End,
                ["straight"] = edge.Straight,
            }).ToList(),
            ["revision_before"] = before.Revision,
            ["revision_after"] = document.Revision,
            ["partial_effects"] = true,
        };
        if (before.BodyCount > 1)
        {
            snapshot["bodies"] = BodySnapshotRows(
                before.Bodies ?? Array.Empty<EdgeBodyState>(), bodyStatesAfter);
        }
        if (extra is not null)
        {
            foreach (var pair in extra)
            {
                snapshot[pair.Key] = pair.Value;
            }
        }

        return snapshot;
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
                faceCountBefore.Value, bodiesBefore.Value, "Скругление", "fillet_retry_not_restored",
                mainBodyFaces: false, null, out _))
        {
            return false;
        }

        var edge = FindStraightEdge(document, start, end);
        if (edge is null)
        {
            throw RetryNotRestored(first, "Скругление", "fillet_retry_not_restored",
                "запрошенное ребро не найдено по геометрии после возврата");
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
                faceCountBefore.Value, bodiesBefore.Value, "Полное скругление", "fillet_retry_not_restored",
                mainBodyFaces: false, null, out _))
        {
            return false;
        }

        var faces = FindRequestedFaces(document, planes);
        if (faces is null)
        {
            throw RetryNotRestored(first, "Полное скругление", "fillet_retry_not_restored",
                "запрошенные грани не найдены однозначно по плоскостям и площадям");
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
        string operation, string notRestoredCode, bool mainBodyFaces,
        IReadOnlyList<EdgeBodyState>? bodyStatesBefore, out DeleteFeatureResult deleted)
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
        int? facesAfter = mainBodyFaces
            ? (int?)CountFaces(document)
            : ReadBodyFaceOccurrences(document).Count;
        var bodiesAfter = CountBodies(document);
        // INVARIANT: with several bodies the restoration proof covers every body, not only the main
        // one; the after values come from the same reader as the before ones.
        var bodyStatesAfter = bodyStatesBefore is null ? null : ReadEdgeBodyStates(document);
        var bodyDetail = string.Empty;
        var multiBodyRestored = bodyStatesBefore is not null
            && BodyStatesRestored(bodyStatesBefore, bodyStatesAfter, out bodyDetail);
        var restored = bodyStatesBefore is null
            ? IsRestorationProven(removedOne, treeRestored, volumeAfter, volumeBefore, facesAfter,
                faceCountBefore, bodiesAfter, bodiesBefore)
            : removedOne && treeRestored && bodiesAfter == bodyStatesBefore.Count && multiBodyRestored;
        if (restored)
        {
            return true;
        }

        var detail = "после удаления признака модель не совпала с исходной: объём "
            + Formatted(volumeBefore) + "→" + Formatted(volumeAfter) + ", граней "
            + faceCountBefore.ToString(CultureInfo.InvariantCulture) + "→"
            + (facesAfter?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + ", тел "
            + bodiesBefore.ToString(CultureInfo.InvariantCulture) + "→"
            + bodiesAfter.ToString(CultureInfo.InvariantCulture);
        if (bodyStatesBefore is not null)
        {
            detail += ", по телам: " + (bodyDetail.Length > 0 ? bodyDetail : "не прочитано");
        }

        throw RetryNotRestored(first, operation, notRestoredCode,
            detail + ", удалено [" + string.Join(", ", deleted.RemovedObjects)
            + "], дерево восстановлено=" + treeRestored.ToString().ToLowerInvariant()
            + ", дерево после [" + string.Join(", ", treeAfterDelete) + "]");
    }

    /// <summary>Every body kept its own volume (within the shared tolerance) and face count.</summary>
    internal static bool BodyStatesRestored(
        IReadOnlyList<EdgeBodyState> before,
        IReadOnlyList<EdgeBodyState>? after,
        out string detail)
    {
        detail = string.Empty;
        if (before.Count == 0)
        {
            detail = "тел до операции не прочитано";
            return false;
        }

        var afterByIndex = new Dictionary<int, EdgeBodyState>();
        foreach (var state in after ?? Array.Empty<EdgeBodyState>())
        {
            if (!afterByIndex.TryAdd(state.Index, state))
            {
                detail = "тело №" + state.Index + " прочитано дважды";
                return false;
            }
        }

        var restored = after is not null && after.Count == before.Count;
        var parts = new List<string>();
        foreach (var state in before)
        {
            if (!afterByIndex.TryGetValue(state.Index, out var now))
            {
                detail = "тело №" + state.Index + " после удаления признака не найдено";
                return false;
            }

            var volumeOk = state.VolumeMm3 is double was && now.VolumeMm3 is double isNow
                && Math.Abs(isNow - was) <= DeclaredExpectation.Tolerance(was);
            var facesOk = state.FaceCount is int faces && now.FaceCount == faces;
            restored &= volumeOk && facesOk;
            parts.Add("№" + state.Index + " объём " + Formatted(state.VolumeMm3) + "→"
                + Formatted(now.VolumeMm3) + ", граней " + FacesText(state.FaceCount) + "→"
                + FacesText(now.FaceCount));
        }

        foreach (var state in after ?? Array.Empty<EdgeBodyState>())
        {
            if (before.All(body => body.Index != state.Index))
            {
                restored = false;
                parts.Add("№" + state.Index + " появилось после удаления");
            }
        }

        detail = string.Join("; ", parts);
        return restored;
    }

    private static string FacesText(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано";

    /// <summary>Whether the post-delete model is proven equal to the pre-call state.</summary>
    internal static bool IsRestorationProven(
        bool removedOne,
        bool treeRestored,
        double? volumeAfter,
        double volumeBefore,
        int? facesAfter,
        int faceCountBefore,
        int bodiesAfter,
        int bodiesBefore) =>
        removedOne && treeRestored && volumeAfter is double now
        && Math.Abs(now - volumeBefore) <= DeclaredExpectation.Tolerance(volumeBefore)
        && facesAfter == faceCountBefore && bodiesAfter == bodiesBefore;

    internal static KompasContractException RetryNotRestored(KompasContractException first,
        string operation, string notRestoredCode, string detail) =>
        new(ErrorCodes.GeometryFailed,
            operation + ": первая попытка закончилась "
            + (SnapshotString(first.Details, "code") ?? first.Code)
            + ". Признак удалён, но возврат модели к исходному состоянию НЕ подтверждён: " + detail
            + ". Повторная попытка не выполнялась.",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["code"] = notRestoredCode,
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

    internal static string EdgeRetryWarning(string prefix, string firstCode, string firstMessage,
        string outcome, string? snapshotSummary = null) =>
        prefix + ": попыток две; первая попытка — " + firstCode + " (" + Shorten(firstMessage)
        + "); признак удалён, возврат модели подтверждён; вторая попытка — " + outcome
        + (snapshotSummary is null ? "" : "; снимок первой попытки: " + snapshotSummary) + ".";

    /// <summary>Per-body rows of the first refusal as one line for the success warning.</summary>
    /// <remarks>INVARIANT: the summary comes from the same snapshot the retry plan read; a single-body
    /// refusal has no per-body rows and adds nothing.
    /// History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
    internal static string? BodySnapshotSummary(KompasContractException first)
    {
        var snapshot = SnapshotOf(first);
        if (snapshot is null || !snapshot.TryGetValue("bodies", out var raw)
            || raw is not IEnumerable<object?> rows)
        {
            return null;
        }

        var parts = new List<string>();
        foreach (var row in rows)
        {
            if (row is not IReadOnlyDictionary<string, object?> map)
            {
                continue;
            }

            var index = SnapshotInt(map, "body_index");
            parts.Add("№" + (index?.ToString(CultureInfo.InvariantCulture) ?? "?") + ": объём "
                + Formatted(SnapshotDouble(map, "volume_before_mm3")) + "→"
                + Formatted(SnapshotDouble(map, "volume_after_mm3")) + ", граней "
                + FacesText(SnapshotInt(map, "face_count_before")) + "→"
                + FacesText(SnapshotInt(map, "face_count_after")));
        }

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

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

    private static bool TrySnapshotBool(
        IReadOnlyDictionary<string, object?> snapshot,
        string key,
        out bool value)
    {
        value = false;
        if (!snapshot.TryGetValue(key, out var raw) || raw is not bool flag)
        {
            return false;
        }

        value = flag;
        return true;
    }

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
