using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;

namespace KompasMcp.Api5Adapter;

/// <summary>Full fillet (SM-10) and variable-radius fillet (SM-09) for profile part-ops-v1.</summary>
/// <remarks>ROUTE: <c>IModelContainer.FullFillets.Add()</c> and <c>IModelContainer.Fillets.Add()</c> through API7;
/// success is proven by reading the feature and measuring the new face, never by <c>Update()=true</c>. LIMIT:
/// one face per full-fillet group and one straight edge for variable radius; the unmeasured modes are refused
/// before mutation. History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
public partial class Api5Session
{
    private const string FullFilletFamily = "full_fillet";
    private const int MaxVariableRadiusPoints = 64;
    // ASSUMPTION: a correct API5->API7 transfer returns the same entity, so its endpoints, length and
    // area agree within this rounding band; a larger difference means a wrong object, not rounding.
    private const double TransferredGeometryToleranceMm = 1e-3;
    private const double TransferredAreaRelativeTolerance = 1e-4;
    private const double TransferredNormalDotMinimum = 0.999999;
    // MEASURED: a circle fitted to a variable-radius section reads up to 3.4% below the requested
    // radius on an acute wedge, so the end-radius band is relative with a floor.
    private const double VariableRadiusToleranceMm = 0.2;
    private const double VariableRadiusRelativeTolerance = 0.05;

    /// <summary>Exactly one of <c>radius_mm</c> and <c>variable_radius</c>; returns whether the points are used.</summary>
    internal static bool RequiresVariableRadius(FilletCommand command)
    {
        if (command.VariableRadius is not null && command.RadiusMm is not null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "radius_mm и variable_radius вместе запрещены: задайте ровно одно из двух. "
                + "Признак не создавался.",
                RetryPolicy.Never);
        }

        if (command.VariableRadius is null && command.RadiusMm is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Для скругления нужно ровно одно из двух: radius_mm (постоянный радиус) или "
                + "variable_radius (точки переменного радиуса). Признак не создавался.",
                RetryPolicy.Never);
        }

        return command.VariableRadius is not null;
    }

    private static double VariableRadiusTolerance(double requestedRadiusMm) =>
        Math.Max(VariableRadiusToleranceMm, Math.Abs(requestedRadiusMm) * VariableRadiusRelativeTolerance);

    /// <summary>Variable-radius fillet of ONE straight edge; points are read back and radii measured on the face.</summary>
    private FilletResult FilletVariableRadius(FilletCommand command)
    {
        ValidateVariableRadiusCommand(command);
        var edgeReference = command.EdgeRefs[0];
        if (!References.TryGet(edgeReference, out var anchor) || anchor is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{edgeReference}' не найдена в реестре.",
                RetryPolicy.ReacquireContext);
        }

        var document = RequireDocument(anchor.DocumentId);
        var revisionAtStart = document.Revision;
        var stored = References.Require(edgeReference, document.Id, document.Revision);
        if (AsInterface<ksEdgeDefinition>(stored.Payload) is not { } edge)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{edgeReference}' указывает не на ребро (kind={stored.Kind}).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (!edge.IsLineSeg())
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Переменный радиус поддерживается только на одном ПРЯМОМ ребре: дуговое ребро "
                + "измерено отдельно и в инструмент не входит. Признак не создавался.",
                RetryPolicy.Never);
        }

        var (start, end) = EdgeEndpoints(edge);
        if (start is null || end is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вершины ребра не прочитаны: привязать радиусы к концам нечем. Признак не создавался.",
                RetryPolicy.Never);
        }

        var requestedLength = SafeDouble(() => edge.GetLength((uint)KompasUnits.LengthMm));

        // The edge itself is consumed by the fillet; its line and the two planes that meet there are
        // taken BEFORE the mutation, because the placement is checked against them afterwards.
        var adjacentPlanes = PlanesThrough(
            PlanarFaces(document).Select(item => item.Shape).ToList(), start, end);

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "причина не известна") +
                ". Переменный радиус создаётся только через IFillet. Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        var unwrapped = UnwrapEdgeToEntity(edge, edgeReference);
        var edge7 = bridge.TransferTo7(unwrapped.Entity) as IModelObject;
        var start7 = bridge.TransferTo7(edge.GetVertex(true)) as IModelObject;
        var end7 = bridge.TransferTo7(edge.GetVertex(false)) as IModelObject;
        if (edge7 is null || start7 is null || end7 is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Ребро или его вершины не перенесены в API7: подать их в IFillet нечем. Признак не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["bridge_failure"] = bridge.BridgeFailure });
        }

        // INVARIANT: the edge presented to IFillet must be the API5 edge that the request names. A
        // transferred object that reads back as another edge is refused before any mutation.
        var edgeGeometry = TransferredEdgeTrace(
            start, end, requestedLength, edge7, unwrapped.Route);
        if (edgeGeometry["matches"] is false)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Ребро, переданное в API7, не совпало с ребром API5: " + edgeGeometry["detail"]
                + ". Признак не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["code"] = "transferred_edge_mismatch",
                    ["transferred_geometry"] = edgeGeometry,
                });
        }

        Warn?.Invoke("fillet transfer trace: " + JsonSerializer.Serialize(edgeGeometry));

        var requested = command.VariableRadius!.OrderBy(point => point.PositionPercent).ToList();
        var beforeFaces = ReadBodyFaceOccurrences(document);
        var beforeIdentity = beforeFaces
            .Where(face => face.Identity is not null)
            .Select(face => face.Identity!)
            .ToHashSet(StringComparer.Ordinal);
        var volumeBefore = ReadVolume(document);
        var bodiesBefore = CountBodies(document);
        var filletsBefore = Api7Fillet.Count(container);
        var beforeFilletTree = TreeFeatureIdentities(document, KompasObjectTypes.Fillet);

        var interiorCoordinates = requested
            .Where(point => point.PositionPercent > 1e-9 && point.PositionPercent < 100 - 1e-9)
            .Select(point => PointOnEdge(start, end, point.PositionPercent / 100d))
            .ToList();
        var (createdPoints, pointFailure) = interiorCoordinates.Count > 0
            ? Api7Pattern.TryCreatePoints(container, interiorCoordinates)
            : (new List<IPoint3D>(), null);
        var createdPointRefs = createdPoints.Count > 0
            ? RegisterPointRefs(document, createdPoints).Select(reference => reference.Id).ToArray()
            : Array.Empty<string>();
        if (pointFailure is not null)
        {
            var partialPoints = VariableRadiusFailurePartial(createdPoints.Count > 0, false);
            if (partialPoints)
            {
                BumpRevision(document, "fillet.variable_radius.failure");
            }

            var details = VariableRadiusFailureSnapshot(
                "variable_radius_points_not_created", pointFailure, document, container, null,
                edgeReference, filletsBefore, createdPointRefs, volumeBefore, bodiesBefore, partialPoints,
                beforeFilletTree);
            AddKompasFailure(details, ReadKompasFailure(document));
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Точки переменного радиуса не созданы: " + pointFailure + ". " + PointsStateText(createdPointRefs),
                RetryPolicy.ReacquireContext,
                partialEffects: partialPoints,
                details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
        }

        var interior = createdPoints.Select((point, index) => (point, index)).ToDictionary(item => item.index, item => item.point);
        var pointObjects = new List<IModelObject?>(requested.Count);
        var pointIndex = 0;
        foreach (var point in requested)
        {
            if (Math.Abs(point.PositionPercent) <= 1e-9)
            {
                pointObjects.Add(start7);
            }
            else if (Math.Abs(point.PositionPercent - 100) <= 1e-9)
            {
                pointObjects.Add(end7);
            }
            else
            {
                pointObjects.Add(interior.TryGetValue(pointIndex, out var created) ? created : null);
                pointIndex++;
            }
        }

        if (pointObjects.Any(point => point is null))
        {
            var partialMap = VariableRadiusFailurePartial(createdPoints.Count > 0, false);
            if (partialMap)
            {
                BumpRevision(document, "fillet.variable_radius.failure");
            }

            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Точки переменного радиуса не сопоставились с запрошенными позициями. Признак не создавался."
                + PointsStateText(createdPointRefs),
                RetryPolicy.ReacquireContext,
                partialEffects: partialMap,
                details: new Dictionary<string, object?>
                {
                    ["failure_snapshot"] = VariableRadiusFailureSnapshot(
                        "variable_radius_points_not_mapped", "точка не сопоставлена", document, container, null,
                        edgeReference, filletsBefore, createdPointRefs, volumeBefore, bodiesBefore, partialMap,
                        beforeFilletTree),
                });
        }

        string? filletName = null;
        try
        {
            ClearKompasResult(document);
            var fillet = container.Fillets?.Add();
            if (fillet is null)
            {
                var partialAdd = VariableRadiusFailurePartial(createdPoints.Count > 0, false);
                if (partialAdd)
                {
                    BumpRevision(document, "fillet.variable_radius.failure");
                }

                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "IModelContainer.Fillets.Add() не отдал IFillet: признак не создавался. "
                    + PointsStateText(createdPointRefs),
                    RetryPolicy.ReacquireContext,
                    partialEffects: partialAdd,
                    details: new Dictionary<string, object?>
                    {
                        ["failure_snapshot"] = VariableRadiusFailureSnapshot(
                            "variable_radius_add_failed", "Fillets.Add() → null", document, container, null,
                            edgeReference, filletsBefore, createdPointRefs, volumeBefore, bodiesBefore,
                            partialAdd, beforeFilletTree, edgeGeometry),
                    });
            }

            filletName = SafeModelName(fillet);
            var added = new List<bool>(requested.Count);
            fillet.BaseObjects = new object[] { edge7 };
            fillet.Radius1 = requested[0].RadiusMm;
            fillet.VariableRadiusOn = true;
            fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
            for (var index = 0; index < requested.Count; index++)
            {
                var point = requested[index];
                added.Add(SafeAddVariableRadius(fillet, pointObjects[index]!, point.RadiusMm,
                    point.PositionPercent));
            }

            var updated = FilletBool(() => fillet.Update());
            if (!updated || added.Any(ok => !ok))
            {
                var rollback = SettleVariableRadiusFailure(document, container, fillet, filletName, filletsBefore,
                    beforeFilletTree);
                var partialNotBuilt = VariableRadiusFailurePartial(createdPoints.Count > 0, rollback.PartialEffects);
                var details = VariableRadiusFailureSnapshot(
                    "variable_radius_not_built", "Update() вернул false или AddVariableRadius отверг точку",
                    document, container, fillet, edgeReference, filletsBefore, createdPointRefs,
                    volumeBefore, bodiesBefore, partialNotBuilt, beforeFilletTree, edgeGeometry);
                details["api7_failure"] = ReadKompasFailure(document);
                details["added"] = added;
                AddKompasFailure(details, ReadKompasFailure(document));
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Скругление с переменным радиусом не построено. " + rollback.Text
                    + PointsStateText(createdPointRefs),
                    RetryPolicy.ReacquireContext,
                    partialEffects: partialNotBuilt,
                    details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
            }

            RebuildApi7AndSettle(container, document);
            BumpRevision(document, "fillet.variable_radius");
            var filletEntity = FindNewTreeFeature(document, KompasObjectTypes.Fillet, beforeFilletTree)
                               ?? FindUniqueTreeEntity(document, filletName, KompasObjectTypes.Fillet)
                               ?? FindUniqueTreeEntity(document, filletName);
            var featureReference = ReferenceForObject("feature", document,
                filletEntity ?? (object)fillet);
            RequireNoApi7FeatureError(document, fillet, featureReference.Id, "Скругление с переменным радиусом",
                extraDetails: new Dictionary<string, object?>
                {
                    ["created_points"] = createdPointRefs.Length,
                    ["created_point_refs"] = createdPointRefs,
                    ["transferred_geometry"] = edgeGeometry,
                },
                messageSuffix: PointsStateText(createdPointRefs));

            var indexOfFillet = FindFilletIndex(container, fillet);
            var readout = indexOfFillet is int foundFilletIndex ? Api7Fillet.Read(container, foundFilletIndex) : null;
            var afterFaces = ReadBodyFaceOccurrences(document);
            var newFaces = afterFaces
                .Where(face => face.Identity is not null && !beforeIdentity.Contains(face.Identity))
                .Where(face => FilletBool(() => face.Face.IsNurbsSurface()) || FilletBool(() => face.Face.IsCylinder())
                               || FilletBool(() => face.Face.IsCone()) || FilletBool(() => face.Face.IsSwept())
                               || FilletBool(() => face.Face.IsRevolved()))
                .ToList();
            var face = newFaces.Count == 1
                ? bridge.TransferTo7(newFaces[0].Face) as IFace
                : null;
            var requestedFractions = requested
                .Select(point => point.PositionPercent / 100d)
                .Concat(requested.Zip(requested.Skip(1),
                        (left, right) => (left.PositionPercent + right.PositionPercent) / 200d))
                .ToArray();
            var sections = face is null
                ? new List<SectionMeasurement>()
                : MeasureSections(face, start, end, requestedFractions);
            var placementPlanePoints = adjacentPlanes.Select(plane => (IReadOnlyList<double>)plane.Point).ToList();
            var placementPlaneNormals = adjacentPlanes.Select(plane => (IReadOnlyList<double>)plane.Direction).ToList();
            var placementChecked = sections.Count > 0;
            var placementObserved = new List<string>();
            if (sections.Count == 0)
            {
                placementObserved.Add(face is null
                    ? "новая грань не найдена"
                    : "сечения новой грани не измерены");
            }

            foreach (var section in sections)
            {
                if (section.Center is null || section.Radius is not double sectionRadius)
                {
                    placementChecked = false;
                    placementObserved.Add("сечение " + section.Fraction.ToString("0.###", CultureInfo.InvariantCulture)
                        + " не прочитано");
                    continue;
                }

                var placement = EdgeSurfaceMatch.VariableRadiusSectionAgainstEdge(
                    section.Center, sectionRadius, placementPlanePoints, placementPlaneNormals);
                if (placement.Adjoins)
                {
                    continue;
                }

                if (placement.Code == "wrong_distance")
                {
                    var placementSnapshot = VariableRadiusFailureSnapshot(
                        "fillet_on_other_edge", "сечение " + (section.Fraction * 100d)
                        .ToString("0.###", CultureInfo.InvariantCulture)
                        + "%: " + placement.Detail, document, container, fillet, edgeReference, filletsBefore,
                        createdPointRefs, volumeBefore, bodiesBefore, true, beforeFilletTree, edgeGeometry);
                    placementSnapshot["requested_edge_start_mm"] = start;
                    placementSnapshot["requested_edge_end_mm"] = end;
                    placementSnapshot["face_count_before"] = beforeFaces.Count;
                    placementSnapshot["section_fraction"] = section.Fraction;
                    placementSnapshot["section_percent"] = section.Fraction * 100d;
                    placementSnapshot["surface_center_mm"] = section.Center;
                    placementSnapshot["surface_radius_mm"] = section.Radius;
                    placementSnapshot["nearest_measured_mm"] = placement.MeasuredMm;
                    placementSnapshot["expected_mm"] = placement.ExpectedMm;
                    placementSnapshot["adjacent_planes"] = adjacentPlanes
                        .Select(plane => (object?)new Dictionary<string, object?>
                        {
                            ["point_mm"] = plane.Point,
                            ["normal"] = plane.Direction,
                        })
                        .ToList();
                    placementSnapshot["surface_sections"] = sections
                        .Select(measured => (object?)new Dictionary<string, object?>
                        {
                            ["fraction"] = measured.Fraction,
                            ["center_mm"] = measured.Center,
                            ["radius_mm"] = measured.Radius,
                            ["point_count"] = measured.PointCount,
                            ["residual_mm"] = measured.Residual,
                        })
                        .ToList();
                    AddKompasFailure(placementSnapshot, ReadKompasFailure(document));
                    throw new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        "Скругление с переменным радиусом не прилегает к запрошенному ребру "
                        + edgeReference + ": " + placement.Detail + " Поверхность находится в центре ("
                        + string.Join(", ", section.Center.Select(coordinate => coordinate.ToString(
                            "0.###", CultureInfo.InvariantCulture))) + ") с радиусом "
                        + sectionRadius.ToString("0.###", CultureInfo.InvariantCulture) + " мм. Признак создан и "
                        + "остался в дереве: удалите его вызовом kompas_delete_feature по feature_ref "
                        + featureReference.Id + " и повторите." + PointsStateText(createdPointRefs),
                        RetryPolicy.ReacquireContext,
                        partialEffects: true,
                        details: new Dictionary<string, object?>
                        {
                            ["code"] = "fillet_on_other_edge",
                            ["failure_snapshot"] = placementSnapshot,
                        });
                }

                placementChecked = false;
                placementObserved.Add(placement.Detail);
            }

            var pointResults = new List<FilletVariablePointDto>(requested.Count);
            for (var index = 0; index < requested.Count; index++)
            {
                var measurement = sections.Count > index ? sections[index] : null;
                pointResults.Add(new FilletVariablePointDto(
                    requested[index].PositionPercent,
                    requested[index].RadiusMm,
                    PointOnEdge(start, end, requested[index].PositionPercent / 100d),
                    measurement?.Radius,
                    measurement?.Residual));
            }

            var volumeAfter = ReadVolume(document);
            var bodiesAfter = CountBodies(document);
            var measuredStart = pointResults.FirstOrDefault(point => Math.Abs(point.PositionPercent) <= 1e-6);
            var measuredEnd = pointResults.FirstOrDefault(point => Math.Abs(point.PositionPercent - 100) <= 1e-6);
            var requested0 = requested[0].RadiusMm;
            var requested100 = requested[^1].RadiusMm;
            var checks = new List<NamedCheck>
            {
                new("variable_radius_points_read",
                    readout?.VariableRadiusCount == requested.Count
                    && readout.VariableRadiusPoints is { } points
                    && requested.All(want => points.Any(have =>
                        Math.Abs(have.PositionPercent - want.PositionPercent) <= 1e-6
                        && Math.Abs(have.RadiusMm - want.RadiusMm) <= 1e-6)),
                    Observed: readout?.VariableRadiusCount?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано",
                    Expected: requested.Count.ToString(CultureInfo.InvariantCulture) + " точек"),
                new("variable_radius_on", readout?.VariableRadiusOn == true,
                    Observed: readout?.VariableRadiusOn?.ToString() ?? "не прочитано",
                    Expected: "true"),
                new("variable_radius_building_type",
                    string.Equals(readout?.VariableRadiusBuildingType,
                        nameof(ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints), StringComparison.Ordinal),
                    Observed: readout?.VariableRadiusBuildingType ?? "не прочитано",
                    Expected: nameof(ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints)),
                new("variable_radius_face_found",
                    face is not null,
                    Observed: newFaces.Count.ToString(CultureInfo.InvariantCulture) + " новых криволинейных граней",
                    Expected: "одна новая криволинейная грань"),
                new("variable_radius_face_adjoins_edge",
                    placementChecked,
                    Observed: placementChecked
                        ? "сечений проверено: " + sections.Count.ToString(CultureInfo.InvariantCulture)
                        : string.Join("; ", placementObserved),
                    Expected: "центр каждого сечения отстоит от обеих смежных граней на измеренный радиус"),
                new("variable_radius_end_radii",
                    measuredStart?.MeasuredRadiusMm is double startRadius
                    && measuredEnd?.MeasuredRadiusMm is double endRadius
                    && Math.Abs(startRadius - requested0) <= VariableRadiusTolerance(requested0)
                    && Math.Abs(endRadius - requested100) <= VariableRadiusTolerance(requested100),
                    Observed: "начало=" + (measuredStart?.MeasuredRadiusMm?.ToString("0.###", CultureInfo.InvariantCulture) ?? "не измерено")
                        + ", конец=" + (measuredEnd?.MeasuredRadiusMm?.ToString("0.###", CultureInfo.InvariantCulture) ?? "не измерено"),
                    Expected: "начало=" + requested0.ToString("0.###", CultureInfo.InvariantCulture)
                        + ", конец=" + requested100.ToString("0.###", CultureInfo.InvariantCulture)),
                new("body_count_unchanged", bodiesAfter == bodiesBefore,
                    Observed: bodiesBefore.ToString(CultureInfo.InvariantCulture) + "→"
                        + bodiesAfter.ToString(CultureInfo.InvariantCulture),
                    Expected: "число тел не изменилось"),
                new("requested_edge_transferred_geometry", edgeGeometry["matches"] is true,
                    Observed: TransferredGeometryDetail(edgeGeometry),
                    Expected: "API7 IEdge имеет те же концы и длину, что ребро API5"),
            };
            var lawChecked = true;
            var lawObserved = new List<string>();
            for (var index = 0; index < requested.Count - 1; index++)
            {
                var left = requested[index];
                var right = requested[index + 1];
                var midFraction = (left.PositionPercent + right.PositionPercent) / 200d;
                var midMeasurement = sections.FirstOrDefault(section =>
                    Math.Abs(section.Fraction - midFraction) <= 1e-9);
                var expectedMid = (left.RadiusMm + right.RadiusMm) / 2d;
                if (midMeasurement?.Radius is not double measured
                    || Math.Abs(measured - expectedMid) > VariableRadiusTolerance(expectedMid))
                {
                    lawChecked = false;
                    lawObserved.Add("не подтверждено между "
                        + left.PositionPercent.ToString("0.###", CultureInfo.InvariantCulture) + "% и "
                        + right.PositionPercent.ToString("0.###", CultureInfo.InvariantCulture) + "%");
                    continue;
                }

                lawObserved.Add(measured.ToString("0.###", CultureInfo.InvariantCulture) + "≈"
                    + expectedMid.ToString("0.###", CultureInfo.InvariantCulture));
            }

            checks.Add(new NamedCheck("variable_radius_law_between_points", lawChecked,
                Observed: lawObserved.Count == 0 ? "точек меньше двух" : string.Join("; ", lawObserved),
                Expected: "линейный закон между соседними точками в допуске "
                    + (VariableRadiusRelativeTolerance * 100d).ToString("0.#", CultureInfo.InvariantCulture)
                    + "% радиуса, но не меньше " + VariableRadiusToleranceMm.ToString("0.###", CultureInfo.InvariantCulture) + " мм"));

            var volumeDelta = volumeBefore is double was && volumeAfter is double now ? now - was : (double?)null;
            var volumeMoved = BodyChangePolicy.VolumeMoved(volumeDelta, volumeBefore);
            if (BodyChangePolicy.MaterialUnchanged(volumeDelta, volumeBefore))
            {
                var details = VariableRadiusFailureSnapshot(
                    "variable_radius_not_applied", "объём не изменился", document, container, fillet,
                    edgeReference, filletsBefore, createdPointRefs, volumeBefore, bodiesBefore, true,
                    beforeFilletTree, edgeGeometry);
                throw new KompasContractException(
                    ErrorCodes.NoGeometryChange,
                    "Скругление с переменным радиусом создано, но тело не изменилось объёмом "
                    + volumeBefore?.ToString("0.###", CultureInfo.InvariantCulture) + "→"
                    + volumeAfter?.ToString("0.###", CultureInfo.InvariantCulture)
                    + ". Признак остался в дереве: feature_ref " + featureReference.Id + ". Удалите его и повторите "
                    + "вызов. Точки: " + PointsStateText(createdPointRefs),
                    RetryPolicy.ReacquireContext,
                    partialEffects: true,
                    details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
            }

            checks.Add(new NamedCheck("volume_changed", volumeMoved,
                Observed: (volumeDelta?.ToString("0.###", CultureInfo.InvariantCulture) ?? "не прочитано"),
                Expected: "объём изменился"));
            var declared = DeclaredExpectation.Evaluate(
                command.ExpectedVolumeDeltaMm3, volumeBefore is double vb && volumeAfter is double va ? vb - va : null,
                () => ReReadDelta(volumeBefore, document));
            if (declared.IsDeclared)
            {
                DeclaredExpectation.AddIfDeclared(checks, "volume_delta", declared);
            }

            var unverified = new List<string>
            {
                "dependent_features_not_enumerated — сохранность зависимых признаков здесь не проверяется",
            };
            if (face is null)
            {
                unverified.Add("variable_radius_face_not_identified — новая криволинейная грань не найдена "
                    + "однозначно: новых граней " + newFaces.Count.ToString(CultureInfo.InvariantCulture));
            }

            if (!placementChecked)
            {
                unverified.Add("variable_radius_face_adjacency_not_checked — прилегание новой грани к "
                    + "запрошенному ребру не проверено: " + string.Join("; ", placementObserved));
            }

            if (!lawChecked)
            {
                unverified.Add("variable_radius_law_between_points_not_checked — закон радиуса между "
                    + "соседними точками не подтверждён измерением: " + string.Join("; ", lawObserved));
            }

            if (volumeBefore is not double || volumeAfter is not double)
            {
                unverified.Add("volume_delta_not_computable — объём до или после не прочитан");
            }
            else if (declared.IsUnverifiable)
            {
                unverified.Add(DeclaredExpectation.UnverifiableReason("объём после скругления", declared));
            }
            else if (declared.IsNotConfirmed)
            {
                unverified.Add(DeclaredExpectation.NotConfirmedReason("объём после скругления", declared));
            }
            else if (!declared.IsDeclared)
            {
                unverified.Add("expected_volume_delta_not_supplied — аналитическое ожидание дельты не "
                    + "задавал вызывающий, численного доказательства нет");
            }

            var geometryConfirmed = checks.All(check => check.Passed || check.Name == "volume_delta");
            var pointRefs = createdPointRefs.Length > 0 ? createdPointRefs : null;
            return new FilletResult(
                ToDto(featureReference, "fillet variable radius"),
                1,
                readout?.RadiusMm,
                bodiesAfter,
                volumeAfter,
                new VerificationDto(
                    geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                    checks,
                    unverified),
                unwrapped.Route,
                DeclaredExpectation.Warnings(declared),
                readout?.VariableRadiusOn,
                readout?.VariableRadiusBuildingType,
                readout?.VariableRadiusCount,
                pointResults,
                pointRefs);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw NameFilletAfterComFailure(document, filletName, KompasObjectTypes.Fillet, beforeFilletTree,
                createdPointRefs, ex, "Скругление с переменным радиусом", revisionAtStart);
        }
    }

    /// <summary>Full fillet from three face groups (one face each, same body, valid chain).</summary>
    private FullFilletResult FullFilletOnce(FullFilletCommand command)
    {
        ValidateFullFilletCommand(command);
        var document = RequireDocument(command.DocumentId);
        var revisionAtStart = document.Revision;
        var side1 = RequireFace(document, command.Side1FaceRefs[0], "side1_face_refs");
        var side2 = RequireFace(document, command.Side2FaceRefs[0], "side2_face_refs");
        var center = RequireFace(document, command.CenterFaceRefs[0], "center_face_refs");
        // INVARIANT: the three planes are read BEFORE the mutation: after the full fillet the requested
        // centre face is consumed, and a wrong-end build can only be told apart by its old plane.
        var requestedFaces = new List<FullFilletRequestedFace>
        {
            new("side1", command.Side1FaceRefs[0], PlanarPlacementOf(side1)),
            new("side2", command.Side2FaceRefs[0], PlanarPlacementOf(side2)),
            new("center", command.CenterFaceRefs[0], PlanarPlacementOf(center)),
        };
        var faces = ReadBodyFaceOccurrences(document);
        var beforeIdentity = faces
            .Where(face => face.Identity is not null)
            .Select(face => face.Identity!)
            .ToHashSet(StringComparer.Ordinal);
        var bodyOf = faces
            .Where(face => face.Identity is not null)
            .GroupBy(face => face.Identity!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().BodyIndex, StringComparer.Ordinal);
        var side1Id = ComIdentity.Of(side1);
        var side2Id = ComIdentity.Of(side2);
        var centerId = ComIdentity.Of(center);
        if (side1Id is null || side2Id is null || centerId is null
            || !bodyOf.TryGetValue(side1Id, out var bodyIndex)
            || !bodyOf.TryGetValue(side2Id, out var side2Body)
            || !bodyOf.TryGetValue(centerId, out var centerBody))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Грани полного скругления не найдены в телах документа: проверить принадлежность телу "
                + "и смежность нечем. Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        if (bodyIndex != side2Body || bodyIndex != centerBody)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Грани полного скругления принадлежат разным телам: это запрещено и справкой "
                + "(все грани одного тела или сшитой поверхности), и измерением. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["body_indices"] = new[] { bodyIndex, side2Body, centerBody },
                });
        }

        var sidesConnect = FacesAdjacent(side1, side2, out var sidesFailure);
        if (sidesFailure is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Смежность боковых граней не прочитана: " + sidesFailure
                + ". Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        if (sidesConnect)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Боковые грани полного скругления смежны между собой: справка требует, чтобы они не были "
                + "смежными. Признак не создавался.",
                RetryPolicy.Never);
        }

        var centerToSide1 = FacesAdjacent(center, side1, out var center1Failure);
        if (center1Failure is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Смежность центральной грани с первой боковой не прочитана: " + center1Failure
                + ". Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        var centerToSide2 = FacesAdjacent(center, side2, out var center2Failure);
        if (center2Failure is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Смежность центральной грани со второй боковой не прочитана: " + center2Failure
                + ". Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        if (!centerToSide1 || !centerToSide2)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Центральная грань полного скругления не смежна с каждой боковой гранью. Признак не создавался.",
                RetryPolicy.Never);
        }

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "причина не известна") +
                ". Полное скругление создаётся через IFullFillet. Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        var side1Seven = bridge.TransferTo7(side1);
        var side2Seven = bridge.TransferTo7(side2);
        var centerSeven = bridge.TransferTo7(center);
        if (side1Seven is null || side2Seven is null || centerSeven is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Грани полного скругления не перенесены в API7: подать их в IFullFillet нечем. Признак не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["bridge_failure"] = bridge.BridgeFailure });
        }

        // INVARIANT: every face presented to IFullFillet must be the API5 face that the request names.
        // A transferred face with another plane or area is refused before any mutation.
        var faceGeometry = new List<Dictionary<string, object?>>
        {
            TransferredFaceTrace("side1", command.Side1FaceRefs[0], requestedFaces[0].Plane, side1Seven),
            TransferredFaceTrace("side2", command.Side2FaceRefs[0], requestedFaces[1].Plane, side2Seven),
            TransferredFaceTrace("center", command.CenterFaceRefs[0], requestedFaces[2].Plane, centerSeven),
        };
        var mismatchedFace = faceGeometry.FirstOrDefault(trace => trace["matches"] is false);
        if (mismatchedFace is not null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Грань " + mismatchedFace["role"] + ", переданная в API7, не совпала с гранью API5: "
                + mismatchedFace["detail"] + ". Признак не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["code"] = "transferred_face_mismatch",
                    ["transferred_geometry"] = faceGeometry,
                });
        }

        Warn?.Invoke("fillet transfer trace: " + JsonSerializer.Serialize(faceGeometry));

        var volumeBefore = ReadVolume(document);
        var bodiesBefore = CountBodies(document);
        var filletsBefore = container.FullFillets?.Count;
        var beforeFullTree = TreeFeatureIdentities(document, KompasObjectTypes.FullFillet);
        string? fullName = null;
        try
        {
            ClearKompasResult(document);
            var full = container.FullFillets?.Add();
            if (full is null)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "IModelContainer.FullFillets.Add() не отдал IFullFillet: признак не создавался.",
                    RetryPolicy.ReacquireContext);
            }

            fullName = SafeModelName(full);
            full.Side1Faces = new object[] { side1Seven };
            full.Side2Faces = new object[] { side2Seven };
            full.CenterFaces = new object[] { centerSeven };
            full.Tangent = false;
            var updated = FilletBool(() => full.Update());
            if (!updated)
            {
                var rollback = SettleFullFilletFailure(document, container, full, fullName, filletsBefore,
                    beforeFullTree);
                var details = FullFilletFailureSnapshot(
                    "full_fillet_not_built", "Update() вернул false", document, container, full, fullName,
                    filletsBefore, volumeBefore, bodiesBefore, rollback.PartialEffects, beforeFullTree,
                    faceGeometry);
                details["side1_face_count"] = command.Side1FaceRefs.Count;
                details["side2_face_count"] = command.Side2FaceRefs.Count;
                details["center_face_count"] = command.CenterFaceRefs.Count;
                AddKompasFailure(details, ReadKompasFailure(document));
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Полное скругление не построено. " + rollback.Text,
                    RetryPolicy.ReacquireContext,
                    partialEffects: rollback.PartialEffects,
                    details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
            }

            RebuildApi7AndSettle(container, document);
            BumpRevision(document, "full_fillet");
            var fullEntity = FindNewTreeFeature(document, KompasObjectTypes.FullFillet, beforeFullTree)
                             ?? FindUniqueTreeEntity(document, fullName, KompasObjectTypes.FullFillet)
                             ?? FindUniqueTreeEntity(document, fullName);
            var featureReference = ReferenceForObject("feature", document,
                fullEntity ?? (object)full);

            var group1 = ReadFaceGroup(document, bridge, full.Side1Faces);
            var group2 = ReadFaceGroup(document, bridge, full.Side2Faces);
            var groupCenter = ReadFaceGroup(document, bridge, full.CenterFaces);
            var centerGroupMatchesRequest = centerId is not null && groupCenter.Faces.Count == 1
                && string.Equals(ComIdentity.Of(groupCenter.Faces[0]), centerId, StringComparison.Ordinal);
            var afterFaces = ReadBodyFaceOccurrences(document);
            var candidates = afterFaces
                .Where(face => face.Identity is not null && !beforeIdentity.Contains(face.Identity))
                .Where(face => FilletBool(() => face.Face.IsCylinder()))
                .Where(face => group1.Faces.Any(side => FacesAdjacentQuiet(face.Face, side, out _)))
                .Where(face => group2.Faces.Any(side => FacesAdjacentQuiet(face.Face, side, out _)))
                .ToList();
            var newFace = candidates.Count == 1 ? candidates[0] : (BodyFaceOccurrence?)null;
            // MEASURED: CenterFaces after success is neither the requested face nor the new cylinder; name
            // only what matched and leave the rest to unverified_aspects.
            // History: docs/decisions/part-ops.md#center-face-group
            var centerGroupIsNewFace = newFace is not null && groupCenter.Faces.Count == 1
                && string.Equals(ComIdentity.Of(groupCenter.Faces[0]), newFace.Identity,
                    StringComparison.Ordinal);
            var centerGroupLabel = centerGroupMatchesRequest ? "запрошенная грань"
                : centerGroupIsNewFace ? "новая цилиндрическая грань"
                : null;
            var radius = newFace is null
                ? null
                : (bridge.TransferTo7(newFace.Face) as IFace)?.Radius;
            double[]? axisPoint = null;
            double[]? axisDirection = null;
            if (newFace is not null)
            {
                var geometry = CylinderGeometry(newFace.Face);
                axisPoint = geometry.CenterMm;
                axisDirection = geometry.AxisMm;
            }
            var volumeAfter = ReadVolume(document);
            var bodiesAfter = CountBodies(document);
            var objectError = ReadApi7FeatureError(full);
            if (FeatureErrorRule.IsRefusal(objectError))
            {
                var snapshot = FullFilletRequestedSnapshot(
                    FeatureErrorRule.DetailCode, document, revisionAtStart, fullName, featureReference.Id,
                    command, requestedFaces, axisPoint, axisDirection, radius, volumeBefore, volumeAfter,
                    bodiesBefore, bodiesAfter, objectError, null, centerGroupMatchesRequest, groupCenter,
                    faceGeometry);
                snapshot["face_count_before"] = faces.Count;
                RefuseFeatureError(document, objectError, featureReference.Id, "Полное скругление",
                    extraDetails: new Dictionary<string, object?> { ["failure_snapshot"] = snapshot });
            }

            var centerPlane = requestedFaces.First(face => face.Role == "center").Plane;
            FacePlacementMatch.Result? centerFaceGone = centerPlane is null
                ? null
                : FacePlacementMatch.RemovedFaceGone(centerPlane, PlanarFacePlacements(document));
            var centerGone = centerFaceGone?.Verdict == FacePlacementMatch.Verdict.Confirmed;
            EdgeSurfaceMatch.Result? placement = null;
            if (requestedFaces.All(face => face.Plane is not null) && newFace is not null
                && radius is > 0 && axisPoint is not null && axisDirection is not null)
            {
                placement = EdgeSurfaceMatch.FullFilletAxisAgainstPlanes(
                    axisPoint, axisDirection, radius.Value,
                    requestedFaces.Select(face => face.Plane!.Point).ToList(),
                    requestedFaces.Select(face => face.Plane!.Normal).ToList());
                if (placement.Value.Code is "wrong_distance" or "not_parallel")
                {
                    var snapshot = FullFilletRequestedSnapshot(
                        "full_fillet_on_other_face", document, revisionAtStart, fullName,
                        featureReference.Id, command, requestedFaces, axisPoint, axisDirection, radius,
                        volumeBefore, volumeAfter, bodiesBefore, bodiesAfter, objectError, centerGone,
                        centerGroupMatchesRequest, groupCenter, faceGeometry);
                    snapshot["face_count_before"] = faces.Count;
                    throw new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        "Полное скругление построено НЕ на запрошенных гранях: " + placement.Value.Detail
                        + " Признак создан и остался в дереве: удалите его вызовом kompas_delete_feature "
                        + "по feature_ref " + featureReference.Id + " и повторите.",
                        RetryPolicy.ReacquireContext,
                        partialEffects: true,
                        details: new Dictionary<string, object?>
                        {
                            ["code"] = "full_fillet_on_other_face",
                            ["feature_ref"] = featureReference.Id,
                            ["partial_effects"] = true,
                            ["failure_snapshot"] = snapshot,
                        });
                }
            }

            var volumeDelta = volumeBefore is double was && volumeAfter is double now ? now - was : (double?)null;
            var volumeMoved = BodyChangePolicy.VolumeMoved(volumeDelta, volumeBefore);
            if (BodyChangePolicy.MaterialUnchanged(volumeDelta, volumeBefore))
            {
                var details = FullFilletFailureSnapshot(
                    "full_fillet_not_applied", "объём не изменился", document, container, full, fullName,
                    filletsBefore, volumeBefore, bodiesBefore, true, beforeFullTree, faceGeometry);
                throw new KompasContractException(
                    ErrorCodes.NoGeometryChange,
                    "Полное скругление построено, но тело не изменилось объёмом "
                    + volumeBefore?.ToString("0.###", CultureInfo.InvariantCulture) + "→"
                    + volumeAfter?.ToString("0.###", CultureInfo.InvariantCulture)
                    + ". Признак остался в дереве: feature_ref " + featureReference.Id
                    + ". Удалите его и повторите вызов.",
                    RetryPolicy.ReacquireContext,
                    partialEffects: true,
                    details: new Dictionary<string, object?> { ["failure_snapshot"] = details });
            }

            var tangentRead = DerivedSafeNullableBool(() => full.Tangent);
            var planesRead = requestedFaces.All(face => face.Plane is not null);
            var placementObserved = FullFilletPlacementObserved(requestedFaces, axisPoint, radius, placement);
            var checks = new List<NamedCheck>
            {
                new("full_fillet_groups_read",
                    group1.Faces.Count == 1 && group2.Faces.Count == 1 && groupCenter.Faces.Count == 1,
                    Observed: "Side1=" + group1.Faces.Count + ", Side2=" + group2.Faces.Count
                        + ", Center=" + groupCenter.Faces.Count
                        + (centerGroupLabel is null ? string.Empty : " (" + centerGroupLabel + ")"),
                    Expected: "по одной грани в каждой из трёх групп"),
                new("full_fillet_tangent_read", tangentRead == false,
                    Observed: tangentRead?.ToString() ?? "не прочитано",
                    Expected: "false"),
                new("center_face_gone", centerGone,
                    Observed: centerFaceGone?.Detail ?? "плоскость центральной грани не прочитана",
                    Expected: "в теле нет грани на плоскости запрошенной центральной грани"),
                new("full_fillet_face_adjoins_planes", placement is { Adjoins: true },
                    Observed: placementObserved,
                    Expected: "ось новой цилиндрической грани отстоит от каждой из трёх запрошенных "
                        + "граней на измеренный радиус"),
                new("fillet_face_found", newFace is not null,
                    Observed: "подходящих цилиндрических граней: " + candidates.Count.ToString(CultureInfo.InvariantCulture),
                    Expected: "одна новая цилиндрическая грань, смежная с обеими боковыми"),
                new("fillet_radius_measured", radius is > 0,
                    Observed: radius?.ToString("0.###", CultureInfo.InvariantCulture) ?? "не измерено",
                    Expected: "радиус новой грани измерен"),
                new("body_count_unchanged", bodiesAfter == bodiesBefore,
                    Observed: bodiesBefore.ToString(CultureInfo.InvariantCulture) + "→"
                        + bodiesAfter.ToString(CultureInfo.InvariantCulture),
                    Expected: "число тел не изменилось"),
                new("volume_changed", volumeMoved,
                    Observed: volumeDelta?.ToString("0.###", CultureInfo.InvariantCulture) ?? "не прочитано",
                    Expected: "объём изменился"),
                new("full_fillet_faces_transferred_geometry",
                    faceGeometry.All(trace => trace["matches"] is true),
                    Observed: string.Join("; ", faceGeometry.Select(trace =>
                        trace["role"] + ": " + trace["detail"])),
                    Expected: "API7 IFace каждой группы имеет ту же плоскость и площадь, что грань API5"),
            };
            var unverified = new List<string>
            {
                "dependent_features_not_enumerated — сохранность зависимых признаков здесь не проверяется",
            };
            if (centerGroupLabel is null)
            {
                unverified.Add("center_face_group_unidentified — группа CenterFaces после успешного "
                    + "построения не совпала по тождеству ни с запрошенной гранью, ни с новой "
                    + "цилиндрической" + (newFace is null ? " (новая грань не найдена)" : string.Empty)
                    + "; её принадлежность телу не доказана");
            }

            if (centerFaceGone is null)
            {
                unverified.Add("center_face_gone_not_checked — плоскость запрошенной центральной грани "
                    + "не прочитана или грань не плоская");
            }
            else if (centerFaceGone.Value.Verdict == FacePlacementMatch.Verdict.Unverified)
            {
                unverified.Add("center_face_gone_not_checked — " + centerFaceGone.Value.Detail);
            }
            else if (!centerGone)
            {
                unverified.Add("center_face_not_removed — " + centerFaceGone.Value.Detail);
            }

            if (tangentRead is null)
            {
                unverified.Add("full_fillet_tangent_not_read — значение Tangent признака не прочитано: "
                    + "подтверждённым его считать нельзя");
            }

            if (!planesRead)
            {
                unverified.Add("full_fillet_face_adjoins_planes_not_checked — плоскость запрошенной грани "
                    + "не прочитана или грань не плоская: "
                    + string.Join(", ", requestedFaces.Where(face => face.Plane is null)
                        .Select(face => face.Role + "=" + face.Reference)));
            }
            else if (placement is null)
            {
                unverified.Add("full_fillet_face_adjoins_planes_not_checked — ось или радиус новой грани "
                    + "не прочитаны: прилегание проверить нечем");
            }
            else if (!placement.Value.Adjoins)
            {
                unverified.Add("full_fillet_face_adjoins_planes_not_checked — " + placement.Value.Detail);
            }

            if (newFace is null)
            {
                unverified.Add("fillet_face_not_identified — новая цилиндрическая грань, смежная с обеими "
                    + "боковыми, не найдена однозначно");
            }

            if (radius is null)
            {
                unverified.Add("fillet_radius_not_measured — радиус новой грани не прочитан");
            }

            var geometryConfirmed = checks.All(check => check.Passed);
            var geometryLevel = geometryConfirmed
                ? VerificationLevel.GeometryChecked
                : VerificationLevel.CallReturned;
            var centerChecked = centerFaceGone?.Verdict is FacePlacementMatch.Verdict.Confirmed
                or FacePlacementMatch.Verdict.Refused;
            if (!planesRead || placement is not { Adjoins: true } || !centerChecked)
            {
                geometryLevel = geometryLevel > VerificationLevel.StructureChecked
                    ? VerificationLevel.StructureChecked
                    : geometryLevel;
            }

            return new FullFilletResult(
                ToDto(featureReference, "full fillet"),
                group1.Faces.Count,
                group2.Faces.Count,
                groupCenter.Faces.Count,
                tangentRead,
                radius,
                bodiesAfter,
                volumeAfter,
                new VerificationDto(
                    geometryLevel,
                    checks,
                    unverified));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw NameFilletAfterComFailure(document, fullName, KompasObjectTypes.FullFillet, beforeFullTree,
                Array.Empty<string>(), ex, "Полное скругление", revisionAtStart);
        }
    }

    /// <summary>Whether a variable-radius failure left something in the model: created points or the
    /// feature. Both the refusal and its snapshot must read the same answer.</summary>
    internal static bool VariableRadiusFailurePartial(bool pointsCreated, bool rollbackPartial) =>
        pointsCreated || rollbackPartial;

    /// <summary>The named refusal for editing a variable-radius fillet.</summary>
    internal static KompasContractException VariableRadiusEditRefusal() => new(
        ErrorCodes.CapabilityUnavailable,
        "Скругление с переменным радиусом не правится: kompas_update_feature меняет только "
        + "постоянный радиус (Radius1), а у переменного радиуса радиусы заданы точками. "
        + "Удалите признак вызовом kompas_delete_feature и создайте заново. Признак не изменён.",
        RetryPolicy.Never,
        details: new Dictionary<string, object?> { ["family"] = FilletFamily });

    /// <summary>The named refusal for editing a full fillet.</summary>
    internal static KompasContractException FullFilletEditRefusal() => new(
        ErrorCodes.CapabilityUnavailable,
        "Полное скругление не правится: его радиус следует из геометрии, а замена групп граней "
        + "не входит. Удалите признак вызовом kompas_delete_feature и создайте заново. "
        + "Признак не изменён.",
        RetryPolicy.Never,
        details: new Dictionary<string, object?> { ["family"] = FullFilletFamily });

    /// <summary>Refuse a variable-radius fillet edit before any mutation.</summary>
    private void RejectVariableRadiusEdit(DocumentEntry document, ksFilletDefinition definition)
    {
        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            return;
        }

        var read = ReadFilletRadius(document, definition.radius, definition);
        if (read is null || (read.VariableRadiusOn != true && read.VariableRadiusCount is not > 0))
        {
            return;
        }

        throw VariableRadiusEditRefusal();
    }

    /// <summary>Validate the unpublished face-group modes before any COM mutation.</summary>
    internal static void ValidateFullFilletCommand(FullFilletCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.DocumentId))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "document_id обязателен: полное скругление адресуется документу и трём группам граней.",
                RetryPolicy.Never);
        }

        static void One(string field, IReadOnlyList<string> refs)
        {
            if (refs.Count == 0)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Группа {field} пуста: полному скруглению нужны все три группы.",
                    RetryPolicy.Never);
            }

            if (refs.Count != 1)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Группа {field} содержит {refs.Count} граней: наборы из нескольких граней не входят "
                    + "(замер дал Update=false). Передайте ровно одну грань в каждой группе. Признак не создавался.",
                    RetryPolicy.Never);
            }
        }

        One("side1_face_refs", command.Side1FaceRefs);
        One("side2_face_refs", command.Side2FaceRefs);
        One("center_face_refs", command.CenterFaceRefs);
        var all = command.Side1FaceRefs.Concat(command.Side2FaceRefs).Concat(command.CenterFaceRefs).ToArray();
        if (all.Distinct(StringComparer.Ordinal).Count() != all.Length)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Одна и та же ссылка на грань указана в нескольких группах: стороны и центральная "
                + "грань должны быть разными. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["face_refs"] = all });
        }
    }

    /// <summary>Validate variable-radius input; no COM call, no mutation.</summary>
    internal static void ValidateVariableRadiusCommand(FilletCommand command)
    {
        if (command.EdgeRefs is not { Count: 1 })
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Переменный радиус входит только для одного прямого ребра; "
                + $"передано рёбер: {command.EdgeRefs?.Count ?? 0}. Признак не создавался.",
                RetryPolicy.Never);
        }

        if (command.VariableRadius is not { Count: >= 2 } points)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Переменному радиусу нужны минимум две точки (начало и конец ребра): одна точка "
                + "не задаёт переменный радиус. Признак не создавался.",
                RetryPolicy.Never);
        }

        if (points.Count > MaxVariableRadiusPoints)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Точек переменного радиуса {points.Count}: предел {MaxVariableRadiusPoints} точек на "
                + "одно ребро (каждая точка — отдельный вызов COM). Признак не создавался.",
                RetryPolicy.Never);
        }

        if (points.Any(point => !double.IsFinite(point.PositionPercent) || point.PositionPercent < 0
                                || point.PositionPercent > 100 || !double.IsFinite(point.RadiusMm)
                                || point.RadiusMm <= 0))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Точка переменного радиуса задана вне 0..100% или с неположительным радиусом. "
                + "Признак не создавался.",
                RetryPolicy.Never);
        }

        if (points.Select(point => point.PositionPercent).Distinct().Count() != points.Count)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Две точки переменного радиуса заданы в одной позиции: радиус в одной точке был бы "
                + "неоднозначен. Признак не создавался.",
                RetryPolicy.Never);
        }

        if (!points.Any(point => Math.Abs(point.PositionPercent) <= 1e-9)
            || !points.Any(point => Math.Abs(point.PositionPercent - 100) <= 1e-9))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Задайте радиусы на обоих концах ребра: точка 0% — начало, точка 100% — конец. "
                + "Иначе радиус у конца не определён. Признак не создавался.",
                RetryPolicy.Never);
        }
    }

    /// <summary>Register group faces and return both registry and numeric references.</summary>
    private FaceGroupRead ReadFaceGroup(
        DocumentEntry document, Api7Bridge bridge, object? value)
    {
        var faces = new List<ksFaceDefinition>();
        var ids = new List<string>();
        var numbers = new List<int>();
        foreach (var item in ArrayItems(value))
        {
            if (item is IModelObject model)
            {
                numbers.Add(model.Reference);
            }
            else if (item is IFace face)
            {
                numbers.Add(face.Reference);
            }

            var face5 = bridge.TransferTo5(item) as ksFaceDefinition
                        ?? AsInterface<ksFaceDefinition>(item);
            if (face5 is not null)
            {
                faces.Add(face5);
                ids.Add(References.Register("face", document.Id, document.Revision, face5).Id);
            }
        }

        return new FaceGroupRead(faces, ids, numbers);
    }

    private static IReadOnlyList<object> ArrayItems(object? value)
    {
        if (value is Array array)
        {
            return array.Cast<object?>().Where(item => item is not null).Select(item => item!).ToArray();
        }

        return value is null ? Array.Empty<object>() : new[] { value };
    }

    private static (double[]? Start, double[]? End) EdgeEndpoints(ksEdgeDefinition edge)
    {
        static double[]? Point(object? vertex) => vertex is ksVertexDefinition value
            && value.GetPoint(out var x, out var y, out var z)
                ? [x, y, z]
                : null;
        return (Point(edge.GetVertex(true)), Point(edge.GetVertex(false)));
    }

    private static double[] PointOnEdge(double[] start, double[] end, double fraction) =>
        [
            start[0] + (end[0] - start[0]) * fraction,
            start[1] + (end[1] - start[1]) * fraction,
            start[2] + (end[2] - start[2]) * fraction,
        ];

    /// <summary>Read what the API5 edge and the transferred API7 object say about the same entity.</summary>
    /// <remarks>INVARIANT: the trace is measured BEFORE <c>IFillet.Update</c>, so a wrong object is
    /// refused before the model changes. TEST: FilletExtTests.</remarks>
    private static Dictionary<string, object?> TransferredEdgeTrace(
        double[] sourceStart, double[] sourceEnd, double? sourceLength, object? transferred, string route)
    {
        double[]? transferredStart = null;
        double[]? transferredEnd = null;
        double? transferredLength = null;
        if (transferred is IEdge edge7)
        {
            try
            {
                if (edge7.GetPoint(true, out var startX, out var startY, out var startZ))
                {
                    transferredStart = [startX, startY, startZ];
                }

                if (edge7.GetPoint(false, out var endX, out var endY, out var endZ))
                {
                    transferredEnd = [endX, endY, endZ];
                }

                transferredLength = SafeDouble(
                    () => edge7.GetLength((ksLengthUnitsEnum)KompasUnits.LengthMm));
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // INVARIANT: an unread transferred edge is a mismatch, never the same object.
            }
        }

        var matches = TransferredEdgeMatches(
            sourceStart, sourceEnd, sourceLength, transferredStart, transferredEnd, transferredLength,
            out var detail);
        return new Dictionary<string, object?>
        {
            ["kind"] = "edge",
            ["unwrap_route"] = route,
            ["api5_start_mm"] = sourceStart,
            ["api5_end_mm"] = sourceEnd,
            ["api5_length_mm"] = sourceLength,
            ["api7_type"] = transferred?.GetType().Name,
            ["api7_interface"] = transferred is IEdge ? "IEdge" : "не IEdge",
            ["api7_start_mm"] = transferredStart,
            ["api7_end_mm"] = transferredEnd,
            ["api7_length_mm"] = transferredLength,
            ["matches"] = matches,
            ["detail"] = detail,
        };
    }

    /// <summary>Read the geometry of an API5 face and its API7 transfer before the feature is built.</summary>
    /// <remarks>INVARIANT: a face of another plane or area is a wrong transfer. TEST: FilletExtTests.</remarks>
    private static Dictionary<string, object?> TransferredFaceTrace(
        string role, string reference, FacePlacementMatch.PlanarFace? sourcePlane, object? transferred)
    {
        var sourceArea = sourcePlane is { } sourceFace && double.IsFinite(sourceFace.AreaMm2)
            ? sourceFace.AreaMm2
            : (double?)null;
        bool? transferredPlanar = null;
        double? transferredArea = null;
        double[]? transferredPoint = null;
        double[]? transferredNormal = null;
        if (transferred is IFace face7)
        {
            try
            {
                transferredPlanar = face7.IsPlanar;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                transferredPlanar = null;
            }

            transferredArea = SafeDouble(
                () => face7.GetArea((ksLengthUnitsEnum)KompasUnits.LengthMm));
            if (face7.MathSurface is IMathSurface3D surface)
            {
                try
                {
                    var u = (surface.ParamUMin + surface.ParamUMax) / 2d;
                    var v = (surface.ParamVMin + surface.ParamVMax) / 2d;
                    if (surface.GetPoint(u, v, out var x, out var y, out var z))
                    {
                        transferredPoint = [x, y, z];
                    }

                    if (surface.GetNormal(u, v, out var nx, out var ny, out var nz))
                    {
                        transferredNormal = [nx, ny, nz];
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    // INVARIANT: unread geometry is recorded as unread, never as a match.
                }
            }
        }

        bool? matches;
        string detail;
        if (sourcePlane is null || sourceArea is null)
        {
            matches = null;
            detail = "плоскость или площадь грани API5 не прочитаны — сравнение невозможно";
        }
        else
        {
            matches = TransferredFaceMatches(
                sourcePlane, sourceArea, transferredPlanar, transferredPoint, transferredNormal, transferredArea,
                out detail);
        }
        return new Dictionary<string, object?>
        {
            ["kind"] = "face",
            ["role"] = role,
            ["face_ref"] = reference,
            ["api5_plane_point_mm"] = sourcePlane?.Point,
            ["api5_plane_normal"] = sourcePlane?.Normal,
            ["api5_area_mm2"] = sourceArea,
            ["api7_type"] = transferred?.GetType().Name,
            ["api7_interface"] = transferred is IFace ? "IFace" : "не IFace",
            ["api7_is_planar"] = transferredPlanar,
            ["api7_surface_point_mm"] = transferredPoint,
            ["api7_surface_normal"] = transferredNormal,
            ["api7_area_mm2"] = transferredArea,
            ["matches"] = matches,
            ["detail"] = detail,
        };
    }

    internal static bool TransferredEdgeMatches(
        double[]? sourceStart, double[]? sourceEnd, double? sourceLength,
        double[]? transferredStart, double[]? transferredEnd, double? transferredLength,
        out string detail)
    {
        if (sourceStart is null || sourceEnd is null || transferredStart is null || transferredEnd is null)
        {
            detail = "концы ребра не прочитаны у API5 или API7";
            return false;
        }

        var startDelta = Distance(sourceStart, transferredStart);
        var endDelta = Distance(sourceEnd, transferredEnd);
        var lengthDelta = sourceLength is double was && transferredLength is double now
            ? Math.Abs(was - now)
            : (double?)null;
        detail = "сдвиг начала " + GeometryNumber(startDelta) + " мм, конца " + GeometryNumber(endDelta)
            + " мм, длина " + GeometryNumber(sourceLength) + "→" + GeometryNumber(transferredLength) + " мм";
        return startDelta <= TransferredGeometryToleranceMm
            && endDelta <= TransferredGeometryToleranceMm
            && lengthDelta is <= TransferredGeometryToleranceMm;
    }

    internal static bool TransferredFaceMatches(
        FacePlacementMatch.PlanarFace? source, double? sourceArea, bool? transferredPlanar,
        double[]? transferredPoint, double[]? transferredNormal, double? transferredArea, out string detail)
    {
        if (source is null || sourceArea is null || transferredPlanar != true || transferredArea is null
            || transferredPoint is null || transferredNormal is null)
        {
            detail = "плоскость, площадь или точка грани не прочитаны";
            return false;
        }

        var sourceNormal = Unit(source.Normal.ToArray());
        var transferredUnit = Unit(transferredNormal);
        var normalDot = Math.Abs(Dot(sourceNormal, transferredUnit));
        var pointDistance = Math.Abs(Dot(sourceNormal, Subtract(transferredPoint, source.Point.ToArray())));
        var areaDelta = Math.Abs(sourceArea.Value - transferredArea.Value);
        var areaAllowed = Math.Max(TransferredGeometryToleranceMm, Math.Abs(sourceArea.Value)
            * TransferredAreaRelativeTolerance);
        detail = "площадь " + GeometryNumber(sourceArea) + "→" + GeometryNumber(transferredArea)
            + " мм², точка от плоскости " + GeometryNumber(pointDistance) + " мм, |dot нормали| "
            + GeometryNumber(normalDot);
        return normalDot >= TransferredNormalDotMinimum
            && pointDistance <= TransferredGeometryToleranceMm
            && areaDelta <= areaAllowed;
    }

    private static string TransferredGeometryDetail(Dictionary<string, object?> trace) =>
        trace.TryGetValue("detail", out var detail) && detail is string text ? text : "не прочитано";

    private static string GeometryNumber(double? value) =>
        value?.ToString("0.######", CultureInfo.InvariantCulture) ?? "не прочитано";

    private static bool SafeAddVariableRadius(IFillet fillet, IModelObject point, double radius,
        double position)
    {
        try
        {
            return fillet.AddVariableRadius(point, radius, position, false);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static bool FilletBool(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static bool FacesAdjacent(ksFaceDefinition left, ksFaceDefinition right, out string? failure)
    {
        failure = null;
        try
        {
            if (left.IsConnectedWith(right))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            failure = ex.GetType().Name + ": " + ex.Message;
            return false;
        }

        try
        {
            return left.ConnectedFaceCollection() is ksFaceCollection connected
                   && Enumerable.Range(0, connected.GetCount())
                       .Any(index => AsInterface<ksFaceDefinition>(connected.GetByIndex(index)) is { } face
                                     && string.Equals(ComIdentity.Of(face), ComIdentity.Of(right),
                                         StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            failure = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    private static bool FacesAdjacentQuiet(ksFaceDefinition left, ksFaceDefinition right, out string? failure) =>
        FacesAdjacent(left, right, out failure);

    private ksFaceDefinition RequireFace(DocumentEntry document, string reference, string field)
    {
        var stored = References.Require(reference, document.Id, document.Revision);
        if (stored.Kind != "face")
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Поле {field} требует ссылку на грань, а '{reference}' указывает на {stored.Kind}.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (AsInterface<ksFaceDefinition>(stored.Payload) is not { } face)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{reference}' не разворачивается в грань. Признак не создавался.",
                RetryPolicy.Never);
        }

        return face;
    }

    private static HashSet<string> TreeFeatureIdentities(DocumentEntry document, int type)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (document.PartNow().EntityCollection(
                    KompasObjectTypes.Of(KompasObjectTypes.OperationElement)) is not ksEntityCollection entities)
            {
                return ids;
            }

            for (var index = 0; index < entities.GetCount(); index++)
            {
                if (entities.GetByIndex(index) is ksEntity entity && entity.type == type
                    && ComIdentity.Of(entity) is { } id)
                {
                    ids.Add(id);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // An unread set is empty: the caller falls back to the name and then to the object.
        }

        return ids;
    }

    private static ksEntity? FindNewTreeFeature(DocumentEntry document, int type,
        IReadOnlySet<string> before)
    {
        try
        {
            if (document.PartNow().EntityCollection(
                    KompasObjectTypes.Of(KompasObjectTypes.OperationElement)) is not ksEntityCollection entities)
            {
                return null;
            }

            ksEntity? found = null;
            var matches = 0;
            for (var index = 0; index < entities.GetCount(); index++)
            {
                if (entities.GetByIndex(index) is ksEntity entity && entity.type == type
                    && ComIdentity.Of(entity) is { } id && !before.Contains(id))
                {
                    found = entity;
                    matches++;
                }
            }

            return matches == 1 ? found : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private sealed record BodyFaceOccurrence(ksFaceDefinition Face, int BodyIndex, string? Identity);

    private sealed record FaceGroupRead(
        IReadOnlyList<ksFaceDefinition> Faces, IReadOnlyList<string> Refs, IReadOnlyList<int> References);

    private List<BodyFaceOccurrence> ReadBodyFaceOccurrences(DocumentEntry document)
    {
        var result = new List<BodyFaceOccurrence>();
        try
        {
            if (document.PartNow().BodyCollection() is not ksBodyCollection bodies)
            {
                return result;
            }

            for (var bodyIndex = 0; bodyIndex < bodies.GetCount(); bodyIndex++)
            {
                if (bodies.GetByIndex(bodyIndex) is not ksBody body
                    || body.FaceCollection() is not ksFaceCollection faces)
                {
                    continue;
                }

                for (var faceIndex = 0; faceIndex < faces.GetCount(); faceIndex++)
                {
                    if (AsInterface<ksFaceDefinition>(faces.GetByIndex(faceIndex)) is { } face)
                    {
                        result.Add(new BodyFaceOccurrence(face, bodyIndex, ComIdentity.Of(face)));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return result;
        }

        return result;
    }

    private int? FindFilletIndex(IModelContainer container, IFillet target)
    {
        if (ComIdentity.Of(target) is not { } wanted || Api7Fillet.Count(container) is not int count)
        {
            return null;
        }

        for (var index = 0; index < count; index++)
        {
            if (container.Fillets[index] is IFillet candidate
                && string.Equals(ComIdentity.Of(candidate), wanted, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return null;
    }

    private sealed record FailureRollback(bool PartialEffects, string Text);

    /// <summary>A COM exception after the feature object exists still names the feature and the points.</summary>
    /// <remarks>INVARIANT: an exception out of a property assignment, rebuild or measurement must not lose
    /// what already stayed in the tree — the client needs the feature reference and the point references.
    /// History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
    private KompasContractException NameFilletAfterComFailure(
        DocumentEntry document, string? featureName, int featureType, IReadOnlySet<string> beforeTree,
        IReadOnlyList<string> createdPointRefs, Exception failure, string operation, long revisionAtStart)
    {
        var revisionBefore = document.Revision;
        var bumped = FailureNeedsRevisionBump(revisionAtStart, revisionBefore);
        if (bumped)
        {
            BumpRevision(document, featureType == KompasObjectTypes.FullFillet
                ? "full_fillet.failure"
                : "fillet.variable_radius.failure");
        }

        var entity = (featureName is null ? null : FindUniqueTreeEntity(document, featureName, featureType))
                     ?? FindUniqueTreeEntity(document, featureName)
                     ?? FindNewTreeFeature(document, featureType, beforeTree);
        string? featureRef = entity is null
            ? null
            : ReferenceForObject("feature", document, entity).Id;
        var details = new Dictionary<string, object?>
        {
            ["code"] = "api7_com_failure",
            ["operation"] = operation,
            ["exception_type"] = failure.GetType().Name,
            ["exception_message"] = failure.Message,
            ["feature_name"] = featureName,
            ["feature_ref"] = featureRef,
            ["revision_before"] = revisionBefore,
            ["revision_after"] = document.Revision,
            ["revision_bumped"] = bumped,
            ["created_points"] = createdPointRefs.Count,
            ["created_point_refs"] = createdPointRefs,
        };
        var snapshot = new Dictionary<string, object?>(details)
        {
            ["partial_effects"] = true,
            ["response_says_partial"] = true,
        };
        details["failure_snapshot"] = snapshot;
        var featureText = featureRef is null
            ? " Признак в дереве не найден."
            : " Признак остался в дереве: feature_ref " + featureRef
              + ", удалите его вызовом kompas_delete_feature.";
        return new KompasContractException(
            ErrorCodes.GeometryFailed,
            operation + ": вызов API7 после создания признака прервался ("
            + failure.GetType().Name + ": " + failure.Message + ")." + featureText
            + PointsStateText(createdPointRefs) + " Ревизия: " + revisionBefore + " → "
            + document.Revision + (bumped ? " (поднята на этом пути)." : " (уже была поднята).")
            + " Признак и точки могли остаться в дереве.",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: details);
    }

    /// <summary>Whether a COM failure after a feature was created still needs its own revision bump.</summary>
    /// <remarks>INVARIANT: a second bump would not name a changed model, so the revision moves only when
    /// the normal creation path had not already moved it.
    /// History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
    internal static bool FailureNeedsRevisionBump(long revisionAtStart, long revisionNow) =>
        revisionAtStart == revisionNow;

    private FailureRollback SettleVariableRadiusFailure(
        DocumentEntry document, IModelContainer container, IFillet fillet, string? filletName,
        int? filletsBefore, IReadOnlySet<string> beforeTree)
    {
        SettleAfterMutation(document);
        BumpRevision(document, "fillet.variable_radius.failure");
        var after = Api7Fillet.Count(container);
        var left = filletsBefore is int before && after is int now ? now > before : (bool?)null;
        var entity = FindNewTreeFeature(document, KompasObjectTypes.Fillet, beforeTree)
                     ?? FindUniqueTreeEntity(document, filletName, KompasObjectTypes.Fillet)
                     ?? FindUniqueTreeEntity(document, filletName);
        var featureRef = left == true
            ? ReferenceForObject("feature", document, entity ?? (object)fillet).Id
            : null;
        var partial = left != false;
        var text = left == true
            ? "Признак остался в дереве: feature_ref " + featureRef
              + "; удалите его и повторите вызов. Скруглений до/после: "
              + (filletsBefore?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "→"
              + (after?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "."
            : "Признак в дереве не остался: скруглений до/после "
              + (filletsBefore?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "→"
              + (after?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + ".";
        return new FailureRollback(partial, text);
    }

    private FailureRollback SettleFullFilletFailure(
        DocumentEntry document, IModelContainer container, IFullFillet full, string? fullName,
        int? fullFilletsBefore, IReadOnlySet<string> beforeTree)
    {
        SettleAfterMutation(document);
        BumpRevision(document, "full_fillet.failure");
        var after = container.FullFillets?.Count;
        var left = fullFilletsBefore is int before && after is int now ? now > before : (bool?)null;
        var entity = FindNewTreeFeature(document, KompasObjectTypes.FullFillet, beforeTree)
                     ?? FindUniqueTreeEntity(document, fullName, KompasObjectTypes.FullFillet)
                     ?? FindUniqueTreeEntity(document, fullName);
        var featureRef = left == true
            ? ReferenceForObject("feature", document, entity ?? (object)full).Id
            : null;
        var partial = left != false;
        var text = left == true
            ? "Признак остался в дереве: feature_ref " + featureRef
              + "; удалите его и повторите вызов. Полных скруглений до/после: "
              + (fullFilletsBefore?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "→"
              + (after?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "."
            : "Признак в дереве не остался: полных скруглений до/после "
              + (fullFilletsBefore?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "→"
              + (after?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + ".";
        return new FailureRollback(partial, text);
    }

    private sealed record FullFilletRequestedFace(
        string Role, string Reference, FacePlacementMatch.PlanarFace? Plane);

    /// <summary>The failure snapshot shared by a full fillet's placement refusal and its feature error.</summary>
    /// <remarks>INVARIANT: the three requested planes, the built axis and radius, the distances and the
    /// read-back of the center group travel together, because a wrong-end build looks like success through
    /// the radius and the volume alone. History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
    private Dictionary<string, object?> FullFilletRequestedSnapshot(
        string code, DocumentEntry document, long revisionAtStart, string? fullName, string? featureRefId,
        FullFilletCommand command, IReadOnlyList<FullFilletRequestedFace> requestedFaces,
        double[]? axisPoint, double[]? axisDirection, double? radius, double? volumeBefore,
        double? volumeAfter, int bodiesBefore, int bodiesAfter, int? objectError, bool? centerGone,
        bool centerGroupMatches, FaceGroupRead groupCenter, object? transferredGeometry = null)
    {
        var planes = new List<object?>();
        foreach (var face in requestedFaces)
        {
            var entry = new Dictionary<string, object?>
            {
                ["role"] = face.Role,
                ["face_ref"] = face.Reference,
                ["plane_point_mm"] = face.Plane?.Point,
                ["plane_normal"] = face.Plane?.Normal,
                ["area_mm2"] = face.Plane?.AreaMm2,
                ["distance_to_axis_mm"] = null,
                ["expected_mm"] = radius,
            };
            if (face.Plane is { } plane && axisPoint is not null
                && EdgeSurfaceMatch.Unit(plane.Normal, out var normal))
            {
                entry["distance_to_axis_mm"] = Math.Abs(Dot(normal, Subtract(axisPoint, plane.Point.ToArray())));
            }

            planes.Add(entry);
        }

        return new Dictionary<string, object?>
        {
            ["code"] = code,
            ["feature_name"] = fullName,
            ["feature_ref"] = featureRefId,
            ["object_error"] = objectError,
            ["side1_face_refs"] = command.Side1FaceRefs,
            ["side2_face_refs"] = command.Side2FaceRefs,
            ["center_face_refs"] = command.CenterFaceRefs,
            ["planes"] = planes,
            ["axis_point_mm"] = axisPoint,
            ["axis_direction"] = axisDirection,
            ["radius_mm"] = radius,
            ["volume_before_mm3"] = volumeBefore,
            ["volume_after_mm3"] = volumeAfter,
            ["bodies_before"] = bodiesBefore,
            ["bodies_after"] = bodiesAfter,
            ["center_face_gone"] = centerGone,
            ["center_face_group_count"] = groupCenter.Faces.Count,
            ["center_face_group_matches_request"] = centerGroupMatches,
            ["center_face_group_refs"] = groupCenter.Refs,
            ["center_face_group_note"] = centerGroupMatches
                ? null
                : "группа CenterFaces после построения указывает на другую грань, а не на запрошенную",
            ["revision_at_start"] = revisionAtStart,
            ["revision_after"] = document.Revision,
            ["partial_effects"] = true,
            ["response_says_partial"] = true,
            ["transferred_geometry"] = transferredGeometry,
        };
    }

    private static string FullFilletPlacementObserved(
        IReadOnlyList<FullFilletRequestedFace> requestedFaces, double[]? axisPoint, double? radius,
        EdgeSurfaceMatch.Result? placement)
    {
        if (placement is null)
        {
            return "прилегание не проверено: ось, радиус или плоскости запрошенных граней не прочитаны";
        }

        if (!placement.Value.Adjoins)
        {
            return placement.Value.Detail;
        }

        var distances = new List<string>();
        foreach (var face in requestedFaces)
        {
            if (face.Plane is not { } plane || axisPoint is null
                || !EdgeSurfaceMatch.Unit(plane.Normal, out var normal))
            {
                continue;
            }

            var distance = Math.Abs(Dot(normal, Subtract(axisPoint, plane.Point.ToArray())));
            distances.Add(face.Role + "=" + distance.ToString("0.000000000", CultureInfo.InvariantCulture));
        }

        return "расстояния: " + string.Join(", ", distances) + "; радиус "
            + (radius?.ToString("0.######", CultureInfo.InvariantCulture) ?? "не прочитан");
    }

    private Dictionary<string, object?> FullFilletFailureSnapshot(
        string code, string? failure, DocumentEntry document, IModelContainer container, IFullFillet? full,
        string? fullName, int? fullFilletsBefore, double? volumeBefore, int bodiesBefore, bool partial,
        IReadOnlySet<string> beforeTree, object? transferredGeometry = null)
    {
        var after = container.FullFillets?.Count;
        bool? left = full is null
            ? null
            : fullFilletsBefore is int before && after is int now ? now > before : null;
        var entity = FindNewTreeFeature(document, KompasObjectTypes.FullFillet, beforeTree)
                     ?? FindUniqueTreeEntity(document, fullName, KompasObjectTypes.FullFillet)
                     ?? FindUniqueTreeEntity(document, fullName);
        string? featureRef = null;
        if (full is not null && left != false)
        {
            featureRef = ReferenceForObject("feature", document, entity ?? (object)full).Id;
        }

        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["api7_failure"] = failure,
            ["feature_name"] = fullName,
            ["feature_ref"] = featureRef,
            ["full_fillets_before"] = fullFilletsBefore,
            ["full_fillets_after"] = after,
            ["feature_left_in_tree"] = left,
            ["volume_before_mm3"] = volumeBefore,
            ["volume_after_mm3"] = ReadVolume(document),
            ["bodies_before"] = bodiesBefore,
            ["bodies_after"] = CountBodies(document),
            ["partial_effects"] = partial,
            ["transferred_geometry"] = transferredGeometry,
        };
        return snapshot;
    }

    private Dictionary<string, object?> VariableRadiusFailureSnapshot(
        string code, string? failure, DocumentEntry document, IModelContainer container, IFillet? fillet,
        string edgeReference, int? filletsBefore, IReadOnlyList<string> createdPointRefs,
        double? volumeBefore, int bodiesBefore, bool partial, IReadOnlySet<string> beforeTree,
        object? transferredGeometry = null)
    {
        var after = Api7Fillet.Count(container);
        var name = SafeModelName(fillet);
        bool? left = fillet is null
            ? null
            : filletsBefore is int before && after is int now ? now > before : null;
        var entity = FindNewTreeFeature(document, KompasObjectTypes.Fillet, beforeTree)
                     ?? FindUniqueTreeEntity(document, name, KompasObjectTypes.Fillet)
                     ?? FindUniqueTreeEntity(document, name);
        string? featureRef = null;
        if (fillet is not null && left != false)
        {
            featureRef = ReferenceForObject("feature", document, entity ?? (object)fillet).Id;
        }

        return new Dictionary<string, object?>
        {
            ["code"] = code,
            ["api7_failure"] = failure,
            ["edge_ref"] = edgeReference,
            ["feature_name"] = name,
            ["feature_ref"] = featureRef,
            ["fillets_before"] = filletsBefore,
            ["fillets_after"] = after,
            ["feature_left_in_tree"] = left,
            ["created_points"] = createdPointRefs.Count,
            ["created_point_refs"] = createdPointRefs,
            ["volume_before_mm3"] = volumeBefore,
            ["volume_after_mm3"] = ReadVolume(document),
            ["bodies_before"] = bodiesBefore,
            ["bodies_after"] = CountBodies(document),
            ["partial_effects"] = partial,
            ["transferred_geometry"] = transferredGeometry,
        };
    }

    internal static string PointsStateText(IReadOnlyList<string> refs) =>
        refs.Count == 0
            ? string.Empty
            : " Созданные точки остались в дереве (" + refs.Count + "): " + string.Join(", ", refs) + ".";

    private sealed record SectionMeasurement(
        double Fraction, double? Radius, double[]? Center, int PointCount, double Residual);

    private List<SectionMeasurement> MeasureSections(
        IFace face, double[] start, double[] end, IReadOnlyList<double> fractions)
    {
        var result = new List<SectionMeasurement>();
        var surface = face.MathSurface as IMathSurface3D;
        var length = Distance(start, end);
        if (surface is null || length <= 1e-9)
        {
            return result;
        }

        var direction = Unit(Subtract(end, start));
        var (edgeIsV, edgeLow, edgeHigh, arcLow, arcHigh) = SurfaceDirections(surface, start, direction);
        foreach (var fraction in fractions)
        {
            var target = fraction * length;
            var points = new List<double[]>();
            for (var i = 0; i < 7; i++)
            {
                var arc = arcLow + (arcHigh - arcLow) * i / 6d;
                if (SurfaceSectionPoint(surface, edgeIsV, arc, target, start, direction,
                        edgeLow, edgeHigh, out var point))
                {
                    points.Add(point);
                }
            }

            if (points.Count < 3 || !FitCircle(points, direction, out var radius, out var center, out var residual))
            {
                result.Add(new SectionMeasurement(fraction, null, null, points.Count, double.NaN));
                continue;
            }

            result.Add(new SectionMeasurement(fraction, radius, center, points.Count, residual));
        }

        return result;
    }

    private static (bool EdgeIsV, double EdgeLow, double EdgeHigh, double ArcLow, double ArcHigh)
        SurfaceDirections(IMathSurface3D surface, double[] start, double[] direction)
    {
        var vSpan = 0d;
        var uSpan = 0d;
        for (var i = 0; i <= 4; i++)
        {
            var u = surface.ParamUMin + (surface.ParamUMax - surface.ParamUMin) * i / 4d;
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            for (var j = 0; j <= 4; j++)
            {
                var v = surface.ParamVMin + (surface.ParamVMax - surface.ParamVMin) * j / 4d;
                if (surface.GetPoint(u, v, out var x, out var y, out var z))
                {
                    var projection = Dot(Subtract([x, y, z], start), direction);
                    min = Math.Min(min, projection);
                    max = Math.Max(max, projection);
                }
            }

            if (double.IsFinite(min) && double.IsFinite(max))
            {
                vSpan = Math.Max(vSpan, max - min);
            }
        }

        for (var j = 0; j <= 4; j++)
        {
            var v = surface.ParamVMin + (surface.ParamVMax - surface.ParamVMin) * j / 4d;
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            for (var i = 0; i <= 4; i++)
            {
                var u = surface.ParamUMin + (surface.ParamUMax - surface.ParamUMin) * i / 4d;
                if (surface.GetPoint(u, v, out var x, out var y, out var z))
                {
                    var projection = Dot(Subtract([x, y, z], start), direction);
                    min = Math.Min(min, projection);
                    max = Math.Max(max, projection);
                }
            }

            if (double.IsFinite(min) && double.IsFinite(max))
            {
                uSpan = Math.Max(uSpan, max - min);
            }
        }

        var edgeIsV = vSpan >= uSpan;
        return edgeIsV
            ? (true, surface.ParamVMin, surface.ParamVMax, surface.ParamUMin, surface.ParamUMax)
            : (false, surface.ParamUMin, surface.ParamUMax, surface.ParamVMin, surface.ParamVMax);
    }

    private static bool SurfaceSectionPoint(
        IMathSurface3D surface, bool edgeIsV, double arcParameter, double target,
        double[] start, double[] direction, double edgeLow, double edgeHigh, out double[] point)
    {
        point = [];
        double Projection(double edgeParameter)
        {
            var u = edgeIsV ? arcParameter : edgeParameter;
            var v = edgeIsV ? edgeParameter : arcParameter;
            return surface.GetPoint(u, v, out var x, out var y, out var z)
                ? Dot(Subtract([x, y, z], start), direction)
                : double.NaN;
        }

        var lowParameter = edgeLow;
        var highParameter = edgeHigh;
        var lowValue = Projection(lowParameter);
        var highValue = Projection(highParameter);
        if (double.IsNaN(lowValue) || double.IsNaN(highValue)
            || target < Math.Min(lowValue, highValue) - 1e-6
            || target > Math.Max(lowValue, highValue) + 1e-6)
        {
            return false;
        }

        for (var iteration = 0; iteration < 48; iteration++)
        {
            var middle = (lowParameter + highParameter) / 2d;
            var value = Projection(middle);
            if (double.IsNaN(value))
            {
                return false;
            }

            if ((value - target) * (lowValue - target) <= 0)
            {
                highParameter = middle;
            }
            else
            {
                lowParameter = middle;
                lowValue = value;
            }
        }

        var parameter = (lowParameter + highParameter) / 2d;
        var finalU = edgeIsV ? arcParameter : parameter;
        var finalV = edgeIsV ? parameter : arcParameter;
        if (!surface.GetPoint(finalU, finalV, out var px, out var py, out var pz))
        {
            return false;
        }

        point = [px, py, pz];
        return true;
    }

    private static bool FitCircle(
        IReadOnlyList<double[]> points, double[] normal, out double radius,
        out double[] center, out double residual)
    {
        radius = 0;
        center = [];
        residual = double.NaN;
        if (points.Count < 3)
        {
            return false;
        }

        var centroid = new[] { 0d, 0d, 0d };
        foreach (var point in points)
        {
            for (var i = 0; i < 3; i++)
            {
                centroid[i] += point[i];
            }
        }

        for (var i = 0; i < 3; i++)
        {
            centroid[i] /= points.Count;
        }

        var axis = Unit(normal);
        var seed = Math.Abs(axis[0]) < 0.9 ? new[] { 1d, 0d, 0d } : new[] { 0d, 1d, 0d };
        var e1 = Unit(Subtract(seed, Scale(axis, Dot(seed, axis))));
        var e2 = Cross(axis, e1);
        var sx = 0d;
        var sy = 0d;
        var sxx = 0d;
        var syy = 0d;
        var sxy = 0d;
        var sxz = 0d;
        var syz = 0d;
        var sz = 0d;
        var n = 0d;
        var coords = new List<double[]>();
        foreach (var point in points)
        {
            var relative = Subtract(point, centroid);
            var x = Dot(relative, e1);
            var y = Dot(relative, e2);
            var z = x * x + y * y;
            coords.Add([x, y]);
            sx += x;
            sy += y;
            sxx += x * x;
            syy += y * y;
            sxy += x * y;
            sxz += x * z;
            syz += y * z;
            sz += z;
            n += 1;
        }

        var matrix = new[,] { { sxx, sxy, sx }, { sxy, syy, sy }, { sx, sy, n } };
        if (!Solve3(matrix, [sxz, syz, sz], out var solution))
        {
            return false;
        }

        var cx = solution[0] / 2d;
        var cy = solution[1] / 2d;
        var squared = solution[2] + cx * cx + cy * cy;
        if (squared <= 0)
        {
            return false;
        }

        radius = Math.Sqrt(squared);
        var fitted = radius;
        residual = coords.Max(c => Math.Abs(Math.Sqrt((c[0] - cx) * (c[0] - cx)
            + (c[1] - cy) * (c[1] - cy)) - fitted));
        center = Add(centroid, Add(Scale(e1, cx), Scale(e2, cy)));
        return double.IsFinite(radius) && radius > 0;
    }

    private static bool Solve3(double[,] matrix, double[] rhs, out double[] solution)
    {
        var a = new double[3, 4];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                a[i, j] = matrix[i, j];
            }

            a[i, 3] = rhs[i];
        }

        for (var column = 0; column < 3; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 3; row++)
            {
                if (Math.Abs(a[row, column]) > Math.Abs(a[pivot, column]))
                {
                    pivot = row;
                }
            }

            if (Math.Abs(a[pivot, column]) < 1e-12)
            {
                solution = [];
                return false;
            }

            if (pivot != column)
            {
                for (var j = column; j < 4; j++)
                {
                    (a[column, j], a[pivot, j]) = (a[pivot, j], a[column, j]);
                }
            }

            for (var row = column + 1; row < 3; row++)
            {
                var factor = a[row, column] / a[column, column];
                for (var j = column; j < 4; j++)
                {
                    a[row, j] -= factor * a[column, j];
                }
            }
        }

        solution = new double[3];
        for (var row = 2; row >= 0; row--)
        {
            var value = a[row, 3];
            for (var j = row + 1; j < 3; j++)
            {
                value -= a[row, j] * solution[j];
            }

            solution[row] = value / a[row, row];
        }

        return true;
    }

    private static double[] Add(double[] left, double[] right) =>
        [left[0] + right[0], left[1] + right[1], left[2] + right[2]];

    private static double[] Scale(double[] value, double factor) =>
        [value[0] * factor, value[1] * factor, value[2] * factor];

    private static double Distance(double[] left, double[] right) =>
        Math.Sqrt(Dot(Subtract(left, right), Subtract(left, right)));

    private static double[] Unit(double[] value)
    {
        var length = Math.Sqrt(Dot(value, value));
        return length <= 1e-15 ? [1d, 0d, 0d] : [value[0] / length, value[1] / length, value[2] / length];
    }

    /// <summary>Read IFullFillet by the tree entity's family and name, groups and measured radius.</summary>
    private FullFilletDto? ReadFullFilletFeature(DocumentEntry document, ksEntity entity, out string? note)
    {
        note = null;
        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            note = "full_fillet_not_read — маршрут API7 не построился: "
                + (bridge.BridgeFailure ?? "причина не известна");
            return null;
        }

        var state = ReadFeatureState(entity);
        var matches = new List<IFullFillet>();
        var count = container.FullFillets?.Count ?? 0;
        for (var index = 0; index < count; index++)
        {
            if (container.FullFillets?.get_FullFillet(index) is not { } full)
            {
                continue;
            }

            var name = SafeModelName(full);
            var ownerName = DerivedSafeString(() => full.Owner?.Name);
            if (string.Equals(name, state.Name, StringComparison.Ordinal)
                || string.Equals(ownerName, state.Name, StringComparison.Ordinal))
            {
                matches.Add(full);
            }
        }

        if (matches.Count == 0 && count == 1)
        {
            if (container.FullFillets?.get_FullFillet(0) is { } single)
            {
                matches.Add(single);
            }
        }

        if (matches.Count != 1)
        {
            note = "full_fillet_not_matched — в IModelContainer.FullFillets "
                + (matches.Count == 0 ? "нет признака с именем" : "несколько признаков с именем")
                + " «" + (state.Name ?? "?") + "»";
            return null;
        }

        var fullFillet = matches[0];
        var group1 = ReadFaceGroup(document, bridge, fullFillet.Side1Faces);
        var group2 = ReadFaceGroup(document, bridge, fullFillet.Side2Faces);
        var groupCenter = ReadFaceGroup(document, bridge, fullFillet.CenterFaces);
        var (radius, radiusNote) = MeasureFullFilletRadius(document, bridge, group1.Faces, group2.Faces);
        if (radiusNote is not null)
        {
            note = radiusNote;
        }

        if (group1.Faces.Count == 0 || group2.Faces.Count == 0 || groupCenter.Faces.Count == 0)
        {
            note = "full_fillet_groups_not_read — группы граней не переведены в API5: "
                + "Side1=" + group1.Faces.Count + ", Side2=" + group2.Faces.Count
                + ", Center=" + groupCenter.Faces.Count;
        }

        return new FullFilletDto(
            group1.Refs,
            group2.Refs,
            groupCenter.Refs,
            group1.References,
            group2.References,
            groupCenter.References,
            DerivedSafeNullableBool(() => fullFillet.Tangent),
            radius);
    }

    /// <summary>Radius of the unique cylinder adjacent to both side faces, or a named gap.</summary>
    private (double? Radius, string? Note) MeasureFullFilletRadius(
        DocumentEntry document, Api7Bridge bridge, IReadOnlyList<ksFaceDefinition> side1,
        IReadOnlyList<ksFaceDefinition> side2)
    {
        if (side1.Count != 1 || side2.Count != 1)
        {
            return (null, "full_fillet_radius_not_read — боковые группы не прочитаны");
        }

        var candidates = ReadBodyFaceOccurrences(document)
            .Where(face => FilletBool(() => face.Face.IsCylinder()))
            .Where(face => FacesAdjacentQuiet(face.Face, side1[0], out _))
            .Where(face => FacesAdjacentQuiet(face.Face, side2[0], out _))
            .ToList();
        if (candidates.Count != 1)
        {
            return (null, "full_fillet_radius_not_read — цилиндрических граней, смежных обеим "
                + "боковым: " + candidates.Count.ToString(CultureInfo.InvariantCulture));
        }

        var radius = (bridge.TransferTo7(candidates[0].Face) as IFace)?.Radius;
        return radius is > 0
            ? (radius, null)
            : (null, "full_fillet_radius_not_read — радиус новой грани не прочитан");
    }

}
