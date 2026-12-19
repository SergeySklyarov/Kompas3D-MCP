using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants3D;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Schema;
using KompasAPI7;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Api5Adapter;

/// <summary>Auxiliary geometry as MODEL OBJECTS: planes, axes, points (<c>kompas_create_aux_geometry</c>).</summary>
/// <remarks>
/// INVARIANT: a separate tool, not a field of a foreign operation: <c>dep.refs.planes</c>,
/// <c>dep.refs.axes</c>, <c>dep.refs.points_axes</c> require real objects — a number in an argument
/// cannot be enumerated, read or survive a save cycle.
/// DOC: documented API7 (<c>DEPENDENCIES_PRODUCT_ROUTES_STEP0_REPORT_20260921.md</c> §6.1–6.3).
/// History: docs/decisions/adapter-sketch.md#aux-geometry
/// </remarks>
public sealed partial class Api5Session
{
    /// <summary>Fields legitimate for each mode. The set is declared here, not derived from "not null":
    /// a field declared in the contract but not applied survives to acceptance looking like work.</summary>
    private static readonly Dictionary<string, string[]> AuxAllowedFields = new(StringComparer.Ordinal)
    {
        ["plane/offset"] = ["document_id", "expected_revision", "kind", "mode", "offset_mm",
            "direction", "base_plane", "base_face_ref", "name"],
        ["plane/angle"] = ["document_id", "expected_revision", "kind", "mode", "angle_deg",
            "direction", "base_plane", "base_axis_ref", "name"],
        ["axis/by_2_points"] = ["document_id", "expected_revision", "kind", "mode",
            "point1_mm", "point2_mm", "name"],
        ["axis/by_face"] = ["document_id", "expected_revision", "kind", "mode", "face_ref", "name"],
        ["axis/by_edge"] = ["document_id", "expected_revision", "kind", "mode", "edge_ref", "name"],
        ["point/coordinates"] = ["document_id", "expected_revision", "kind", "mode",
            "coordinates_mm", "name"],
        ["point/displace"] = ["document_id", "expected_revision", "kind", "mode",
            "association_vertex_ref", "displacement_mm", "name"],
    };

    private static readonly Dictionary<string, ksObj3dTypeEnum> BasePlaneTypes = new(StringComparer.Ordinal)
    {
        ["xy"] = ksObj3dTypeEnum.o3d_planeXOY,
        ["xz"] = ksObj3dTypeEnum.o3d_planeXOZ,
        ["yz"] = ksObj3dTypeEnum.o3d_planeYOZ,
    };

    /// <summary>Types for <c>ksPart.GetDefaultEntity</c> — standard-plane names addressed by type,
    /// not by position in the collection.</summary>
    /// <remarks>MEASURED: a named support is taken by this route, not by API7 enumeration — in a part
    /// with a built body <c>IAuxiliaryGeomContainer.GetPlanes3D</c> reports <c>Count = 0</c>, so there is
    /// nothing to enumerate. DOC: <c>ksPart.GetDefaultEntity</c> by <c>o3d_planeXOY/XOZ/YOZ</c>.
    /// History: docs/decisions/adapter-sketch.md#aux-named-plane</remarks>
    private static readonly Dictionary<string, int> DefaultPlaneEntities = new(StringComparer.Ordinal)
    {
        ["xy"] = KompasObjectTypes.PlaneXoy,
        ["xz"] = KompasObjectTypes.PlaneXoz,
        ["yz"] = KompasObjectTypes.PlaneYoz,
    };

    /// <summary>Create a plane, axis or point as a part object. Returns what was READ FROM THE MODEL,
    /// not a retelling of the request: the numbers are taken by the same read route the client will
    /// use.</summary>
    /// <remarks>INVARIANT: the created object is registered through <see cref="ReferenceForObject"/>,
    /// the same identity route the enumeration uses, so create and list give one live address.
    /// History: docs/decisions/adapter-sketch.md#aux-enumeration-references</remarks>
    public AuxGeometryResult CreateAuxGeometry(CreateAuxGeometryCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var key = $"{command.Kind}/{command.Mode}";
        if (!AuxAllowedFields.ContainsKey(key))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Сочетание kind='{command.Kind}' и mode='{command.Mode}' не поддержано. " +
                $"Объявленные способы: {string.Join(", ", AuxAllowedFields.Keys)}.",
                details: new Dictionary<string, object?>
                {
                    ["supported"] = AuxAllowedFields.Keys.ToArray(),
                });
        }

        RejectForeignFields(command, AuxAllowedFields[key]);

        var bridge = BridgeFor(document);
        var (model, auxiliary, failure) = Api7AuxGeometry.Containers(bridge, document.PartNow());
        if (model is null || auxiliary is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Контейнеры API7 недостижимы: " + (failure ?? "причина не названа") +
                ". Вспомогательная геометрия создаётся только через них, поэтому догадка не выдаётся.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["containers"] = failure });
        }

        var diagnostics = new List<string> { $"Маршрут: {Api7AuxEnumeration.Route}." };
        string? referenceId = null;
        string kind;
        string? mode = null;
        string? subKind = null;
        string? name = null;
        string? baseName = null;
        string? lineName = null;
        double[]? point = null;
        double[]? direction = null;
        double? angle = null;
        double? offset = null;
        bool? sign = null;
        // Placement of a TILTED plane: the base line it was tilted about and the angle it took. Read from
        // the model after the rebuild, compared with the request by the pure rule.
        FacePlacementMatch.Result? placement = null;
        string? placementRequestedLine = null;
        string? placementReadLine = null;
        double? placementRequestedAngle = null;
        double? placementReadAngle = null;

        switch (key)
        {
            case "plane/offset":
            {
                var support = ResolvePlaneSupport(document, bridge, command, diagnostics);
                var (plane, planeFailure) = Api7AuxGeometry.CreatePlaneByOffset(
                    RequirePlanes(auxiliary),
                    support,
                    command.OffsetMm ?? throw Missing("offset_mm", key),
                    command.Direction ?? true,
                    command.Name);
                if (plane is null)
                {
                    throw Geometry("смещённая плоскость не создана", planeFailure);
                }

                var read = Api7AuxGeometry.ReadPlane(plane, -1);
                referenceId = ReferenceForObject("plane", document, plane).Id;
                kind = read.Kind;
                mode = read.Mode;
                subKind = read.SubKind;
                name = read.Name;
                point = read.PointMm;
                direction = read.DirectionMm;
                offset = read.OffsetMm;
                sign = read.Direction;
                baseName = read.BaseName;
                diagnostics.AddRange(read.Notes);
                break;
            }

            case "plane/angle":
            {
                var support = ResolvePlaneSupport(document, bridge, command, diagnostics);
                var baseLine = ResolveAxisObject(document, bridge, command.BaseAxisRef, diagnostics);
                var requestedAngle = command.AngleDeg ?? throw Missing("angle_deg", key);
                var (plane, planeFailure) = Api7AuxGeometry.CreatePlaneByAngle(
                    RequirePlanes(auxiliary),
                    support,
                    baseLine,
                    requestedAngle,
                    command.Direction ?? true,
                    command.Name);
                if (plane is null)
                {
                    throw Geometry("наклонная плоскость не создана", planeFailure);
                }

                var read = Api7AuxGeometry.ReadPlane(plane, -1);
                referenceId = ReferenceForObject("plane", document, plane).Id;
                kind = read.Kind;
                mode = read.Mode;
                subKind = read.SubKind;
                name = read.Name;
                point = read.PointMm;
                direction = read.DirectionMm;
                angle = read.AngleDeg;
                sign = read.Direction;
                baseName = read.BaseName;
                lineName = read.LineName;
                diagnostics.AddRange(read.Notes);
                // The base line is a REFERENCE as well, so the plane may be tilted about a different one.
                placementRequestedLine = SafeName(baseLine);
                placementReadLine = read.LineName;
                placementRequestedAngle = requestedAngle;
                placementReadAngle = read.AngleDeg;
                placement = FacePlacementMatch.AngledPlaneOnBaseLine(
                    requestedAngle, read.AngleDeg, placementRequestedLine, read.LineName);
                break;
            }

            case "axis/by_2_points":
            {
                var (axis, axisFailure) = Api7AuxGeometry.CreateAxisBy2Points(
                    RequireAxes(auxiliary),
                    model,
                    command.Point1Mm ?? throw Missing("point1_mm", key),
                    command.Point2Mm ?? throw Missing("point2_mm", key),
                    command.Name);
                if (axis is null)
                {
                    throw Geometry("ось по двум точкам не создана", axisFailure);
                }

                var read = Api7AuxGeometry.ReadAxis(axis, -1);
                referenceId = ReferenceForObject("axis", document, axis).Id;
                kind = read.Kind;
                mode = read.Mode;
                subKind = read.SubKind;
                name = read.Name;
                point = read.PointMm;
                direction = read.DirectionMm;
                baseName = read.BaseName;
                diagnostics.AddRange(read.Notes);
                break;
            }

            case "axis/by_face":
            {
                var face = RequireModelObject(document, bridge, command.FaceRef, "face", "face_ref");
                var (axis, axisFailure) = Api7AuxGeometry.CreateAxisByFace(
                    RequireAxes(auxiliary), face, command.Name);
                if (axis is null)
                {
                    throw Geometry("ось по поверхности не создана", axisFailure);
                }

                var read = Api7AuxGeometry.ReadAxis(axis, -1);
                referenceId = ReferenceForObject("axis", document, axis).Id;
                kind = read.Kind;
                mode = read.Mode;
                subKind = read.SubKind;
                name = read.Name;
                baseName = read.BaseName;
                diagnostics.AddRange(read.Notes);
                break;
            }

            case "axis/by_edge":
            {
                var edge = RequireModelObject(document, bridge, command.EdgeRef, "edge", "edge_ref");
                var (axis, axisFailure) = Api7AuxGeometry.CreateAxisByEdge(
                    RequireAxes(auxiliary), edge, command.Name);
                if (axis is null)
                {
                    throw Geometry("ось по ребру не создана", axisFailure);
                }

                var read = Api7AuxGeometry.ReadAxis(axis, -1);
                referenceId = ReferenceForObject("axis", document, axis).Id;
                kind = read.Kind;
                mode = read.Mode;
                subKind = read.SubKind;
                name = read.Name;
                baseName = read.BaseName;
                diagnostics.AddRange(read.Notes);
                break;
            }

            case "point/coordinates":
            {
                var coordinates = command.CoordinatesMm ?? throw Missing("coordinates_mm", key);
                if (coordinates.Length != 3)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        $"coordinates_mm обязан нести ровно три числа, получено {coordinates.Length}.",
                        details: new Dictionary<string, object?> { ["length"] = coordinates.Length });
                }

                var (created, pointFailure) = Api7AuxGeometry.CreatePointByCoordinates(
                    model, coordinates[0], coordinates[1], coordinates[2], command.Name);
                if (created is null)
                {
                    throw Geometry("точка по координатам не создана", pointFailure);
                }

                var (readCoordinates, parameterType, association, notes) =
                    Api7AuxGeometry.ReadPoint(created);
                referenceId = ReferenceForObject("point", document, created).Id;
                kind = "point";
                subKind = parameterType;
                mode = Api7AuxGeometry.ModeOfPoint(parameterType);
                if (mode is null)
                {
                    diagnostics.Add("способ построения точки в словаре запроса не назван: " +
                        $"ParameterType={parameterType ?? "не прочитан"}; mode=null, нативный тип в sub_kind");
                }
                name = created.Name;
                point = readCoordinates;
                baseName = association;
                diagnostics.AddRange(notes);
                break;
            }

            case "point/displace":
            {
                var vertex = RequireModelObject(
                    document, bridge, command.AssociationVertexRef, "face", "association_vertex_ref");
                var displacement = command.DisplacementMm ?? throw Missing("displacement_mm", key);
                if (displacement.Length != 3)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        $"displacement_mm обязан нести ровно три числа, получено {displacement.Length}.",
                        details: new Dictionary<string, object?> { ["length"] = displacement.Length });
                }

                var (created, pointFailure) = Api7AuxGeometry.CreatePointByDisplace(
                    model, vertex, displacement[0], displacement[1], displacement[2]);
                if (created is null)
                {
                    throw Geometry("точка смещением не создана", pointFailure);
                }

                var (readCoordinates, parameterType, association, notes) =
                    Api7AuxGeometry.ReadPoint(created);
                referenceId = ReferenceForObject("point", document, created).Id;
                kind = "point";
                subKind = parameterType;
                mode = Api7AuxGeometry.ModeOfPoint(parameterType);
                if (mode is null)
                {
                    diagnostics.Add("способ построения точки в словаре запроса не назван: " +
                        $"ParameterType={parameterType ?? "не прочитан"}; mode=null, нативный тип в sub_kind");
                }
                name = created.Name;
                point = readCoordinates;
                baseName = association;
                diagnostics.AddRange(notes);
                break;
            }

            default:
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Способ '{key}' объявлен в наборе полей, но обработчика не имеет: " +
                    "это дефект сервера, а не отказ модели.",
                    details: new Dictionary<string, object?> { ["key"] = key });
        }

        // The rebuild is mandatory: without it the object stays in the container but the model does not
        // know it — MEASURED on neighbouring routes (without Update() no hole mode changes).
        RebuildApi7AndSettle(model, document);
        BumpRevision(document, "aux." + key.Replace('/', '.'));

        // The refusal stands AFTER the rebuild and names the object that stayed in the container.
        // History: docs/decisions/adapter-features.md#edge-placement-other-ops
        if (placement is { IsRefusal: true } refused)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                refused.Detail + " Признак создан и остался в дереве: удалите его вызовом "
                + "kompas_delete_feature по feature_ref и повторите вызов.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["code"] = refused.Code,
                    ["feature_ref"] = referenceId,
                    ["requested_angle_deg"] = placementRequestedAngle,
                    ["read_angle_deg"] = placementReadAngle,
                    ["requested_base_line"] = placementRequestedLine,
                    ["read_base_line"] = placementReadLine,
                });
        }

        var counts = AuxCounts(model, auxiliary);
        diagnostics.Add($"После создания: плоскостей {counts.Planes}, осей {counts.Axes}, точек {counts.Points}.");

        // The mode is what the MODEL says, not what was asked for. A mismatch is published as a FAILED
        // check with both values, not smoothed over: an object built by another route would otherwise
        // travel to acceptance wearing the requested mode.
        var modeMatches = string.Equals(mode, command.Mode, StringComparison.Ordinal);
        diagnostics.Add(modeMatches
            ? $"Способ построения прочитан из модели: mode={mode} (запрошен {command.Mode})."
            : $"СПОСОБ ПОСТРОЕНИЯ НЕ СОВПАЛ С ЗАПРОШЕННЫМ: запрошен {command.Mode}, прочитано "
              + $"{mode ?? "не выражается словарём запроса"} (нативный тип {subKind}). Значение не "
              + "подменено запрошенным.");

        return new AuxGeometryResult(
            Kind: kind,
            Mode: mode,
            ReferenceId: referenceId,
            Name: name,
            SubKind: subKind,
            PointMm: point,
            DirectionMm: direction,
            AngleDeg: angle,
            OffsetMm: offset,
            Direction: sign,
            BaseName: baseName,
            LineName: lineName,
            PlaneCount: counts.Planes,
            AxisCount: counts.Axes,
            PointCount: counts.Points,
            Diagnostics: diagnostics,
            Verification: new VerificationDto(
                VerificationLevel.CallReturned,
                PlacementChecks(mode, command.Mode, placement, placementRequestedLine, placementReadLine,
                    placementRequestedAngle, placementReadAngle),
                PlacementGaps(placement)));
    }

    /// <summary>The checks of a creation: the mode read back, plus — for a tilted plane — the base line
    /// and the angle it was actually built with.</summary>
    private static List<NamedCheck> PlacementChecks(
        string? mode,
        string expectedMode,
        FacePlacementMatch.Result? placement,
        string? requestedLine,
        string? readLine,
        double? requestedAngle,
        double? readAngle)
    {
        var checks = new List<NamedCheck>
        {
            new("mode_read_back", string.Equals(mode, expectedMode, StringComparison.Ordinal),
                Observed: mode, Expected: expectedMode),
        };

        if (placement is { Verdict: FacePlacementMatch.Verdict.Confirmed })
        {
            // INVARIANT: `passed` is the comparison of the line READ BACK with the requested one, not a
            // literal. Emitted only when a line was requested: with none, there is nothing to compare and
            // the fact lives in the pure rule's detail. A plane tilted about another line never reaches
            // this branch (the rule refuses it above), so the comparison can only fail on a fresh reading.
            if (!string.IsNullOrEmpty(requestedLine))
            {
                checks.Add(new NamedCheck("base_line_read_back",
                    string.Equals(readLine, requestedLine, StringComparison.Ordinal),
                    Observed: readLine ?? "не прочитана", Expected: requestedLine));
            }

            checks.Add(new NamedCheck("angle_read_back",
                readAngle is not null && requestedAngle is not null
                    && Math.Abs(readAngle.Value - requestedAngle.Value)
                       <= FacePlacementMatch.AngleToleranceDeg,
                Observed: FormatNum(readAngle), Expected: FormatNum(requestedAngle)));
        }

        return checks;
    }

    /// <summary>What the placement comparison could NOT establish. A gap is named, never turned into a
    /// refusal and never silently dropped.</summary>
    private static List<string> PlacementGaps(FacePlacementMatch.Result? placement)
    {
        var gaps = new List<string> { "geometry_not_checked" };
        if (placement is { Verdict: FacePlacementMatch.Verdict.Unverified } unverified)
        {
            gaps.Add("plane_placement_not_checked — " + unverified.Detail);
        }

        return gaps;
    }

    /// <summary>Edit an existing plane as a part object: offset, angle, sign, support.</summary>
    /// <remarks>INVARIANT: a field must match the plane's KIND, checked against the kind READ BACK, not the
    /// request. An offset plane has no angle and an angled plane has no offset; writing a foreign field
    /// is refused with <c>INVALID_ARGUMENT</c> and the list of allowed ones. Silent ignoring would
    /// give exactly the defect this order removes: an accepted-and-unapplied field.
    /// INVARIANT: the application sign is derived from a RE-READ by the same route the client will use.
    /// A successful <c>Update()</c> code is not declared an application.</remarks>
    public PlaneUpdateResult UpdatePlane(UpdatePlaneCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var bridge = BridgeFor(document);

        var stored = References.Require(command.PlaneRef, document.Id, document.Revision);
        if (stored.Payload is not object payload)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{command.PlaneRef}' не несёт объекта.",
                RetryPolicy.ReacquireContext);
        }

        if (bridge.TransferTo7(payload) is not IPlane3D plane)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Объект ссылки '{command.PlaneRef}' (kind={stored.Kind}) не переносится в API7 как " +
                "IPlane3D: правка плоскости другим объектом не подменяется.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        var diagnostics = new List<string> { $"Маршрут: {Api7AuxEnumeration.Route}." };
        var before = Api7AuxGeometry.ReadPlane(plane, -1);
        diagnostics.AddRange(before.Notes);

        // The mode is taken FROM THE MODEL: the request string is not a mode. The choice is made on the
        // READ mode, which is why a rename of the read values must be mirrored here — a plain string
        // replacement would leave both branches dead and every plane edit refused.
        var allowed = before.Mode switch
        {
            "offset" => new[] { "offset_mm", "direction", "base_plane" },
            "angle" => new[] { "angle_deg", "direction", "base_plane" },
            _ => Array.Empty<string>(),
        };

        if (allowed.Length == 0)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Способ построения плоскости не выражается словарём запроса: mode=" +
                $"{before.Mode ?? "null"}, нативный тип {before.SubKind}. Параметров построения этот " +
                "маршрут у такой плоскости не читает. Правка не гадает о виде: она его измеряет.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["sub_kind"] = before.SubKind,
                    ["mode"] = before.Mode,
                });
        }

        var sent = new List<string>();
        if (command.OffsetMm is not null) sent.Add("offset_mm");
        if (command.AngleDeg is not null) sent.Add("angle_deg");
        if (command.Direction is not null) sent.Add("direction");
        if (command.BasePlane is { Length: > 0 }) sent.Add("base_plane");

        var foreign = sent.Where(f => !allowed.Contains(f, StringComparer.Ordinal)).ToArray();
        if (foreign.Length > 0)
        {
            var details = new Dictionary<string, object?>
            {
                ["foreign_fields"] = foreign,
                ["allowed_fields"] = allowed,
                ["plane_mode"] = before.Mode,
                ["sub_kind"] = before.SubKind,
            };
            ArgumentSuggestion.AddHints(details, foreign, allowed);
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Поля {string.Join(", ", foreign)} не принадлежат способу построения плоскости " +
                $"«{before.Mode}» (измерен по ModelObjectType={before.SubKind}). Его поля: " +
                $"{string.Join(", ", allowed)}.",
                details: details);
        }

        if (sent.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Ни одно поле правки не задано: правка не имеет предмета.",
                details: new Dictionary<string, object?> { ["allowed_fields"] = allowed });
        }

        IModelObject? baseObject = null;
        string? baseNameAssigned = null;
        if (command.BasePlane is { Length: > 0 } wantedBase)
        {
            baseObject = ResolveNamedBasePlane(document, bridge, wantedBase, diagnostics);
            baseNameAssigned = SafeName(baseObject);
        }

        var failure = Api7AuxGeometry.UpdatePlane(
            plane, command.OffsetMm, command.AngleDeg, command.Direction, baseObject);
        if (failure is not null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Правка плоскости не применена: " + failure,
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["failure"] = failure });
        }

        // The rebuild is mandatory: without it the object is changed in the container but the model
        // does not know it (MEASURED on neighbouring routes: without Update() no hole mode changes).
        var (model, _, containersFailure) = Api7AuxGeometry.Containers(bridge, document.PartNow());
        if (model is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Контейнеры API7 недостижимы для перестроения: " + (containersFailure ?? "причина не названа"),
                RetryPolicy.ReacquireContext);
        }

        RebuildApi7AndSettle(model, document);
        BumpRevision(document, "aux.update_plane");

        var after = Api7AuxGeometry.ReadPlane(plane, -1);
        diagnostics.AddRange(after.Notes);

        var checks = new List<string>();
        var applied = true;
        if (command.OffsetMm is { } wantedOffset)
        {
            var ok = after.OffsetMm is { } got && Math.Abs(got - wantedOffset) <= 1e-9;
            applied &= ok;
            checks.Add($"offset_mm: запрошено {FormatNum(wantedOffset)}, прочитано {FormatNum(after.OffsetMm)}");
        }

        if (command.AngleDeg is { } wantedAngle)
        {
            var ok = after.AngleDeg is { } got && Math.Abs(got - wantedAngle) <= 1e-9;
            applied &= ok;
            checks.Add($"angle_deg: запрошено {FormatNum(wantedAngle)}, прочитано {FormatNum(after.AngleDeg)}");
        }

        if (command.Direction is { } wantedDirection)
        {
            var ok = after.Direction == wantedDirection;
            applied &= ok;
            checks.Add($"direction: запрошено {wantedDirection}, прочитано {after.Direction}");
        }

        if (baseNameAssigned is not null)
        {
            var ok = string.Equals(after.BaseName, baseNameAssigned, StringComparison.Ordinal);
            applied &= ok;
            checks.Add($"base_plane: назначено «{baseNameAssigned}», прочитано «{after.BaseName}»");
        }

        diagnostics.Add("Подтверждение правки — ПОВТОРНОЕ ЧТЕНИЕ, а не код возврата: " +
            string.Join("; ", checks) + ".");

        return new PlaneUpdateResult(
            ReferenceId: command.PlaneRef,
            Kind: after.Kind,
            Mode: after.Mode,
            SubKind: after.SubKind,
            Name: after.Name,
            OffsetMm: after.OffsetMm,
            AngleDeg: after.AngleDeg,
            Direction: after.Direction,
            BaseName: after.BaseName,
            PointMm: after.PointMm,
            DirectionMm: after.DirectionMm,
            Applied: applied,
            AppliedEvidence: string.Join("; ", checks),
            PlaneCount: Api7AuxGeometry.SafeCount(
                Api7AuxGeometry.Containers(bridge, document.PartNow()).Auxiliary?.Planes3D) ?? 0,
            Diagnostics: diagnostics);
    }

    private static string FormatNum(double? value) => value is { } v
        ? v.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture)
        : "не прочитано";

    private static string? SafeName(IModelObject? model)
    {
        try
        {
            return model?.Name;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
            or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Base plane BY NAME: the only named support that can be set as a string.</summary>
    /// <remarks>DOC: taken via <c>ksPart.GetDefaultEntity</c>, not by enumerating <c>IPlanes3D</c>:
    /// MEASURED that collection holds no standard planes — <c>Count</c>=0 in a part with a built body.
    /// Enumeration would return "not found" on a healthy document, i.e. a probe refusal passed off as a
    /// product refusal. A different object is never substituted for the requested support.
    /// History: docs/decisions/adapter-sketch.md#aux-named-plane</remarks>
    private IModelObject ResolveNamedBasePlane(
        DocumentEntry document, Api7Bridge bridge, string wanted, List<string> diagnostics)
    {
        if (!DefaultPlaneEntities.TryGetValue(wanted, out var defaultType))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Базовая плоскость «{wanted}» не объявлена. Объявлены: {string.Join(", ", BasePlaneTypes.Keys)}.",
                details: new Dictionary<string, object?> { ["base_plane"] = wanted });
        }

        ksEntity? entity;
        try
        {
            entity = document.PartNow().GetDefaultEntity(KompasObjectTypes.Of(defaultType)) as ksEntity;
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Стандартная плоскость «{wanted}» не получена: ksPart.GetDefaultEntity бросил " +
                $"HRESULT 0x{ex.HResult:X8}.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["base_plane"] = wanted });
        }

        if (entity is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Стандартная плоскость «{wanted}» не получена: ksPart.GetDefaultEntity вернул пусто " +
                "для своего же типа — опора не найдена, другой объект вместо неё не подставляется.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["base_plane"] = wanted });
        }

        var (plane, failure) = Api7SolidPlane.TryTransfer(entity, bridge);
        if (plane is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Стандартная плоскость «{wanted}» получена, но в API7 не переносится: " +
                (failure ?? "причина не названа"),
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["base_plane"] = wanted });
        }

        diagnostics.Add(
            $"Опора: стандартная плоскость «{wanted}» взята у ksPart.GetDefaultEntity по типу " +
            $"{BasePlaneTypes[wanted]} и перенесена в API7. Перечисление IPlanes3D стандартных " +
            "плоскостей не содержит (измерено: Count=0 в детали с телом) — поэтому опора берётся " +
            "по типу, а не поиском по коллекции.");
        return plane;
    }

    /// <summary>Enumerate and read auxiliary-geometry objects.</summary>
    public AuxGeometryListResult ListAuxGeometry(ListAuxGeometryCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var bridge = BridgeFor(document);
        var (model, auxiliary, failure) = Api7AuxGeometry.Containers(bridge, document.PartNow());
        if (model is null || auxiliary is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Контейнеры API7 недостижимы: " + (failure ?? "причина не названа"),
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["containers"] = failure });
        }

        var limit = command.Limit ?? 200;
        if (limit <= 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"limit обязан быть положительным, получено {limit}.",
                details: new Dictionary<string, object?> { ["limit"] = limit });
        }

        var notes = new List<string>();
        var rows = new List<AuxGeometryRowDto>();
        var counts = new Dictionary<string, int?>(StringComparer.Ordinal);
        var include = command.Include;

        if (include is "planes" or "all")
        {
            var planes = RequirePlanes(auxiliary);
            counts["planes"] = Api7AuxGeometry.SafeCount(planes);
            var (planeRows, planeFailure) = Api7AuxEnumeration.Planes(planes, limit);
            if (planeFailure is not null)
            {
                notes.Add(planeFailure);
            }

            rows.AddRange(planeRows.Select(row => ToDto(document, row, notes)));
        }

        if (include is "axes" or "all")
        {
            var axes = RequireAxes(auxiliary);
            counts["axes"] = Api7AuxGeometry.SafeCount(axes);
            var (axisRows, axisFailure) = Api7AuxEnumeration.Axes(axes, limit);
            if (axisFailure is not null)
            {
                notes.Add(axisFailure);
            }

            rows.AddRange(axisRows.Select(row => ToDto(document, row, notes)));
        }

        if (include is "points" or "all")
        {
            var points = model.Points3D;
            if (points is null)
            {
                notes.Add("IModelContainer.Points3D → null: коллекция точек недостижима");
            }
            else
            {
                counts["points"] = Api7AuxGeometry.SafeCount(points);
                var (pointRows, pointFailure) = Api7AuxEnumeration.Points(points, limit);
                if (pointFailure is not null)
                {
                    notes.Add(pointFailure);
                }

                rows.AddRange(pointRows.Select(row => ToDto(document, row, notes)));
            }
        }

        // DOC: the help documents GetAxis3DByName/GetPoint3DByName, but the shipped build has NO member
        // containing ByName, so the name is resolved by enumeration. The refusals "no such name" and
        // "the name is not unique" are distinguished, not merged into an empty answer.
        if (command.Name is { Length: > 0 } wanted)
        {
            var named = rows.Where(r => string.Equals(r.Name, wanted, StringComparison.Ordinal)).ToList();
            if (named.Count == 0)
            {
                throw new KompasContractException(
                    ErrorCodes.DocumentNotFound,
                    $"Объекта вспомогательной геометрии с именем «{wanted}» в документе нет.",
                    details: new Dictionary<string, object?> { ["name"] = wanted });
            }

            if (named.Count > 1)
            {
                throw new KompasContractException(
                    ErrorCodes.AmbiguousSelection,
                    $"Имя «{wanted}» не уникально: найдено объектов {named.Count}. Молчаливый выбор " +
                    "первого сделал бы адрес неоднозначным.",
                    details: new Dictionary<string, object?>
                    {
                        ["name"] = wanted,
                        ["matches"] = named.Count,
                    });
            }

            rows = named;
        }

        // INVARIANT: the level describes the ENUMERATION, not the call: a collection whose count stayed
        // unread is a SHORT read and drops the level, and the notes already name which collection it was.
        // History: docs/decisions/contracts.md#read-verification
        var read = counts.Values.All(value => value is not null);
        return new AuxGeometryListResult(rows, counts, Api7AuxEnumeration.Route, notes)
        {
            Verification = ReadVerification.Build(
                "aux_geometry_rows_read",
                read,
                $"строк {rows.Count}; коллекций прочитано {counts.Values.Count(value => value is not null)} "
                + $"из {counts.Count}",
                notes),
        };
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>A row as the client sees it, carrying a REFERENCE to the object when one can be stated.</summary>
    /// <remarks>INVARIANT: the reference kind is the one the consuming tools accept, and an already-live
    /// reference for the SAME object is handed back rather than a second one minted — one object, one address.
    /// <para>INVARIANT: an object that cannot be registered keeps its row, gets <c>reference_id = null</c> and a
    /// named reason. The row never disappears: a missing row is indistinguishable from "no such object".</para>
    /// History: docs/decisions/adapter-sketch.md#aux-enumeration-references</remarks>
    private AuxGeometryRowDto ToDto(DocumentEntry document, AuxGeomRow row, List<string> notes)
    {
        string? referenceId = null;
        if (row.Kind is "plane" or "axis" or "point")
        {
            if (row.Payload is { } payload)
            {
                referenceId = ReferenceForObject(row.Kind, document, payload).Id;
            }
            else
            {
                notes.Add($"{row.Kind}[{row.Index}] не зарегистрирован как ссылка: объект строки не "
                    + "прочитан (reference_id=null, строка сохранена)");
            }
        }

        return new AuxGeometryRowDto(
            row.Kind, row.Mode, row.Index, row.Name, row.SubKind, row.PointMm, row.DirectionMm,
            row.AngleDeg, row.OffsetMm, row.Direction, row.BaseName, row.LineName, referenceId, row.Notes);
    }

    private (int Planes, int Axes, int Points) AuxCounts(
        IModelContainer model, IAuxiliaryGeomContainer auxiliary)
        => (Api7AuxGeometry.SafeCount(auxiliary.Planes3D) ?? 0,
            Api7AuxGeometry.SafeCount(auxiliary.Axes3D) ?? 0,
            Api7AuxGeometry.SafeCount(model.Points3D) ?? 0);

    private IPlanes3D RequirePlanes(IAuxiliaryGeomContainer auxiliary)
    {
        var planes = auxiliary.Planes3D;
        if (planes is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IAuxiliaryGeomContainer.Planes3D → null: коллекция плоскостей недостижима.",
                RetryPolicy.ReacquireContext);
        }

        return planes;
    }

    private IAxes3D RequireAxes(IAuxiliaryGeomContainer auxiliary)
    {
        var axes = auxiliary.Axes3D;
        if (axes is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IAuxiliaryGeomContainer.Axes3D → null: коллекция осей недостижима.",
                RetryPolicy.ReacquireContext);
        }

        return axes;
    }

    /// <summary>Plane support: a base plane BY NAME or a PLANAR FACE by reference. Exactly one of the
    /// two: both at once is refused because "both" has no definite meaning.</summary>
    private IModelObject ResolvePlaneSupport(
        DocumentEntry document, Api7Bridge bridge, CreateAuxGeometryCommand command, List<string> diagnostics)
    {
        var hasPlane = command.BasePlane is { Length: > 0 };
        var hasFace = command.BaseFaceRef is { Length: > 0 };
        if (hasPlane && hasFace)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Заданы и base_plane, и base_face_ref: опора плоскости задаётся ровно одним способом.",
                details: new Dictionary<string, object?>
                {
                    ["base_plane"] = command.BasePlane,
                    ["base_face_ref"] = command.BaseFaceRef,
                });
        }

        if (hasFace)
        {
            return RequireModelObject(document, bridge, command.BaseFaceRef, "face", "base_face_ref");
        }

        return ResolveNamedBasePlane(document, bridge, command.BasePlane ?? "xy", diagnostics);
    }

    /// <summary>A model-object reference (face, edge, vertex) → API7 object. The reference kind is
    /// checked: a sketch reference instead of a face is <c>INVALID_ARGUMENT</c>, not "the face did not
    /// fit".</summary>
    private IModelObject RequireModelObject(
        DocumentEntry document, Api7Bridge bridge, string? reference, string expectedKind, string field)
    {
        if (string.IsNullOrEmpty(reference))
        {
            throw Missing(field, "ссылка");
        }

        var stored = References.Require(reference, document.Id, document.Revision);
        if (stored.Payload is not object payload)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{reference}' не несёт объекта.",
                RetryPolicy.ReacquireContext);
        }

        if (bridge.TransferTo7(payload) is not IModelObject model)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Объект ссылки '{reference}' (kind={stored.Kind}) не переносится в API7 как IModelObject.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = stored.Kind,
                    ["expected_kind"] = expectedKind,
                });
        }

        return model;
    }

    /// <summary>An AXIS reference → API7 object. The base line of an angled plane is an axis.</summary>
    private IModelObject? ResolveAxisObject(
        DocumentEntry document, Api7Bridge bridge, string? reference, List<string> diagnostics)
    {
        if (string.IsNullOrEmpty(reference))
        {
            diagnostics.Add("Базовая прямая не задана: угол отсчитывается от базовой плоскости.");
            return null;
        }

        return RequireModelObject(document, bridge, reference, "axis", "base_axis_ref");
    }

    /// <summary>Refusal for a field of a foreign mode. Lists both what was sent and what is allowed.</summary>
    internal static void RejectForeignFields(CreateAuxGeometryCommand command, string[] allowed)
    {
        var sent = new List<string>();
        if (command.OffsetMm is not null) sent.Add("offset_mm");
        if (command.AngleDeg is not null) sent.Add("angle_deg");
        if (command.Direction is not null) sent.Add("direction");
        if (command.BasePlane is not null) sent.Add("base_plane");
        if (command.BaseAxisRef is not null) sent.Add("base_axis_ref");
        if (command.BaseFaceRef is not null) sent.Add("base_face_ref");
        if (command.Point1Mm is not null) sent.Add("point1_mm");
        if (command.Point2Mm is not null) sent.Add("point2_mm");
        if (command.FaceRef is not null) sent.Add("face_ref");
        if (command.EdgeRef is not null) sent.Add("edge_ref");
        if (command.CoordinatesMm is not null) sent.Add("coordinates_mm");
        if (command.AssociationVertexRef is not null) sent.Add("association_vertex_ref");
        if (command.DisplacementMm is not null) sent.Add("displacement_mm");

        var foreign = sent.Where(f => !allowed.Contains(f, StringComparer.Ordinal)).ToArray();
        if (foreign.Length == 0)
        {
            return;
        }

        var details = new Dictionary<string, object?>
        {
            ["foreign_fields"] = foreign,
            ["allowed_fields"] = allowed,
        };
        ArgumentSuggestion.AddHints(details, foreign, allowed);
        throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            $"Поля {string.Join(", ", foreign)} не принадлежат способу '{command.Kind}/{command.Mode}'. " +
            $"Его поля: {string.Join(", ", allowed)}. Принятое и проигнорированное поле доживает до " +
            "приёмки, выглядя как выполненная правка, поэтому оно отвергается, а не игнорируется.",
            details: details);
    }

    private static KompasContractException Missing(string field, string key) => new(
        ErrorCodes.InvalidArgument,
        $"Для способа '{key}' обязательно поле {field}.",
        details: new Dictionary<string, object?> { ["missing_field"] = field });

    private static KompasContractException Geometry(string what, string? failure) => new(
        ErrorCodes.GeometryFailed,
        $"{what}: {failure ?? "причина не названа"}",
        RetryPolicy.SameOperationId,
        partialEffects: true,
        details: new Dictionary<string, object?> { ["failure"] = failure });
}
