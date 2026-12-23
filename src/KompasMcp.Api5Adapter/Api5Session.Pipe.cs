using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Interference;

namespace KompasMcp.Api5Adapter;

/// <summary>Tube element (SM-06) through the typed twin of the installed kAPI7.tlb.</summary>
/// <remarks>ROUTE: <c>IModelContainer.PipeElements.Add()</c> -> <c>IPipeElement</c>. Success is proved
/// by reading the feature and measuring the new faces, not by <c>Update()=true</c>. LIMIT: the doublediameter
/// mode only; wall thickness, DiameterBaseObject, intersection and closed trajectories are refused.
/// History: docs/decisions/part-ops.md#pipe-element</remarks>
public partial class Api5Session
{
    private const string PipeFamily = "pipe";
    private const int PipeBuildingTwoDiameters = 0;
    private const double PipeDiameterToleranceMm = 0.01;
    private const double PipePathToleranceMm = 0.01;
    private const double PipeVolumeRelativeTolerance = 0.005;
    private const double PipeVertexToleranceMm = 1e-4;

    /// <summary>Verifies the tube's own or the client's volume expectation with the matching tolerance.</summary>
    /// <remarks>INVARIANT: 0.5% belongs ONLY to the tool's own calculation on a multi-edge chain; a
    /// client-declared expectation is compared by DeclaredExpectation's project tolerance. MEASURED: the
    /// kernel builds a chain approximately, so its own calculation needs the wider tolerance.
    /// History: docs/decisions/part-ops.md#pipe-element</remarks>
    internal static DeclaredExpectationOutcome EvaluatePipeVolume(
        double expectedMm3, double? measuredMm3, bool ownCalculation, int? edgeCount,
        Func<double?>? rereadMm3 = null)
    {
        if (!ownCalculation)
        {
            return DeclaredExpectation.Evaluate(expectedMm3, measuredMm3, rereadMm3);
        }

        if (measuredMm3 is not double measured)
        {
            return new DeclaredExpectationOutcome(
                DeclaredExpectationVerdict.Unverifiable, expectedMm3, null,
                DeclaredExpectation.Tolerance(expectedMm3));
        }

        var strict = DeclaredExpectation.Tolerance(expectedMm3);
        if (Math.Abs(measured - expectedMm3) <= strict)
        {
            return new DeclaredExpectationOutcome(
                DeclaredExpectationVerdict.Confirmed, expectedMm3, measured, strict);
        }

        if (edgeCount is null)
        {
            return new DeclaredExpectationOutcome(
                DeclaredExpectationVerdict.Unverifiable, expectedMm3, measured, strict,
                "pipe_trajectory_edges_not_read — число рёбер траектории не прочитано: допуск "
                + "собственного расчёта на цепочке выбрать нечем, поэтому расхождение не считается "
                + "несовпадением");
        }

        var tolerance = edgeCount > 1 ? Math.Abs(expectedMm3) * PipeVolumeRelativeTolerance : strict;
        return Math.Abs(measured - expectedMm3) <= tolerance
            ? new DeclaredExpectationOutcome(
                DeclaredExpectationVerdict.Confirmed, expectedMm3, measured, tolerance)
            : new DeclaredExpectationOutcome(
                DeclaredExpectationVerdict.NotConfirmed, expectedMm3, measured, tolerance);
    }

    /// <summary>Lowers a tube level when its volume expectation was not confirmed.</summary>
    internal static VerificationLevel PipeVolumeLevel(
        VerificationLevel level, DeclaredExpectationOutcome outcome) =>
        outcome.IsUnverifiable && level > VerificationLevel.StructureChecked
            ? VerificationLevel.StructureChecked
            : DeclaredExpectation.CapLevel(level, outcome);

    /// <summary>Names which of the three revision outcomes a failed tube mutation reached.</summary>
    internal static string PipeRevisionOutcomeText(bool bumpedHere, bool bumpedEarlier) =>
        bumpedHere ? "поднята здесь"
        : bumpedEarlier ? "поднята раньше"
        : "не поднималась";

    /// <summary>The documented pipe page carries no lower version; v24 is the measured baseline.</summary>
    internal static bool PipeElementAvailable(string? applicationVersion) =>
        InterferenceRules.MajorVersion(applicationVersion) is { } major && major >= 24;

    /// <summary>Cross-section area of the annulus, mm², with inner = 0 for a solid tube.</summary>
    internal static double PipeElementArea(double outerDiameterMm, double innerDiameterMm) =>
        Math.PI / 4d * (outerDiameterMm * outerDiameterMm - innerDiameterMm * innerDiameterMm);

    /// <summary>Analytic volume of a new body: annulus area times trajectory length.</summary>
    internal static double PipeElementExpectedVolume(
        double outerDiameterMm, double innerDiameterMm, double pathLengthMm) =>
        PipeElementArea(outerDiameterMm, innerDiameterMm) * pathLengthMm;

    /// <summary>Input rules that reject a tube call before any model object is created.</summary>
    internal static void ValidatePipeElementCommand(PipeElementCommand command)
    {
        var hasPath = !string.IsNullOrWhiteSpace(command.PathRef);
        var hasEdges = command.EdgeRefs is { Count: > 0 };
        if (hasPath == hasEdges)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Траектория задаётся ровно одним способом: path_ref на эскиз или одно ребро тела. "
                + "Оба поля сразу или ни одного — признак не создавался.",
                RetryPolicy.Never);
        }

        if (!double.IsFinite(command.OuterDiameterMm) || command.OuterDiameterMm <= 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Наружный диаметр обязан быть положительным числом: труба с нулевым или "
                + "отрицательным диаметром не строится. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["outer_diameter_mm"] = command.OuterDiameterMm,
                });
        }

        var inner = command.InnerDiameterMm ?? 0d;
        if (!double.IsFinite(inner) || inner < 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Внутренний диаметр не может быть отрицательным. Ноль или отсутствие поля — "
                + "сплошная труба. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["inner_diameter_mm"] = inner });
        }

        if (inner >= command.OuterDiameterMm)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Внутренний диаметр обязан быть меньше наружного: стенка нулевой или отрицательной "
                + "толщины не строится. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["outer_diameter_mm"] = command.OuterDiameterMm,
                    ["inner_diameter_mm"] = inner,
                });
        }

        if (command.ExpectedVolumeMm3 is double expected
            && (!double.IsFinite(expected) || expected < 0d))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Ожидание объёма обязано быть неотрицательным конечным числом. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["expected_volume_mm3"] = expected });
        }

        if (command.EdgeRefs is { Count: > 1 })
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Ребро тела как траектория подтверждено только для ОДНОГО ребра. Цепочка рёбер тела "
                + "не измерялась: задайте эскиз или одно ребро. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["edge_refs"] = command.EdgeRefs });
        }

        if (command.EdgeRefs is { Count: > 0 } && command.Operation != PipeElementOperation.NewBody)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Ребро тела как траектория подтверждено только для нового тела; вырез и объединение "
                + "по ребру тела не измерялись. Задайте path_ref. Признак не создавался.",
                RetryPolicy.Never);
        }
    }

    internal static string PipeOperationName(PipeElementOperation operation) => operation switch
    {
        PipeElementOperation.NewBody => "new_body",
        PipeElementOperation.Cut => "cut",
        PipeElementOperation.Union => "union",
        _ => operation.ToString().ToLowerInvariant(),
    };

    internal static string PipeBuildingTypeName(int? code) => code switch
    {
        0 => "two_diameters",
        1 => "wall_thickness",
        null => "not_read",
        _ => "unknown_" + code.Value.ToString(CultureInfo.InvariantCulture),
    };

    internal static string PipeOperationResultName(int? code) => code switch
    {
        0 => "union",
        1 => "new_body",
        2 => "cut",
        3 => "intersect",
        null => "not_read",
        _ => "unknown_" + code.Value.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The refusal of replacing the trajectory of an existing tube.</summary>
    internal static KompasContractException PipeTrajectoryEditRefusal() => new(
        ErrorCodes.CapabilityUnavailable,
        "Траектория трубчатого элемента не заменяется: измерено, что правка эскиза на v25 "
        + "перестраивает элемент, а на v24 оставляет его без траектории. Удалите признак вызовом "
        + "kompas_delete_feature и создайте заново. Признак не изменён.",
        RetryPolicy.Never,
        details: new Dictionary<string, object?> { ["family"] = PipeFamily });

    private sealed record PipeTrajectorySource(object Value, double LengthMm, int EdgeCount, string Source);

    private sealed record PipePathSegment(double[] Start, double[] End);

    private sealed record PipePartState(double? Volume, int BodyCount, int FaceCount);

    internal sealed record PipeExistingTrajectory(
        int? EdgeCount, IReadOnlyList<double> ArcRadiiMm, bool RadiiUnread, bool StraightUnconfirmed, string? Note);

    /// <summary>Reads the trajectory of an existing tube before its diameters are changed.</summary>
    private PipeExistingTrajectory ReadPipeTrajectory(IPipeElementTwin pipe, Api7Bridge bridge)
    {
        object? raw;
        try
        {
            raw = pipe.get_Trajectory();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return new PipeExistingTrajectory(null, Array.Empty<double>(), true, false,
                "get_Trajectory не прочитан (" + ex.GetType().Name + ")");
        }

        if (raw is null)
        {
            return new PipeExistingTrajectory(null, Array.Empty<double>(), true, false,
                "get_Trajectory вернул null");
        }

        var items = PipeItems(raw);
        if (items.Count == 0)
        {
            return new PipeExistingTrajectory(null, Array.Empty<double>(), true, false, "траектория пуста");
        }

        var radii = new List<double>();
        var unread = false;
        var straightUnconfirmed = false;
        foreach (var item in items)
        {
            if (item is not IEdge edge)
            {
                // A single body edge is stored as a model object. Its straightness must be READ back:
                // a human-made feature can carry an arc edge or a spatial curve there.
                if (!(items.Count == 1 && raw is not Array && raw is IModelObject)
                    || !PipeObjectIsStraightEdge(bridge, raw))
                {
                    straightUnconfirmed = true;
                }

                continue;
            }

            try
            {
                if (edge.IsCircle)
                {
                    unread = true;
                }
                else if (edge.IsArc)
                {
                    var radius = PipeArcRadius(edge);
                    if (radius is double value)
                    {
                        radii.Add(value);
                    }
                    else
                    {
                        unread = true;
                    }
                }
                else if (!edge.IsStraight)
                {
                    unread = true;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                unread = true;
            }
        }

        return new PipeExistingTrajectory(items.Count, radii, unread, straightUnconfirmed, null);
    }

    /// <summary>Whether a trajectory held as a model object reads back as ONE STRAIGHT edge.</summary>
    /// <remarks>INVARIANT: an unread object is not a straight edge. MEASURED: a body edge reaches
    /// get_Trajectory as IModelObject and is transferred back to the API5 ksEdgeDefinition.
    /// History: docs/decisions/part-ops.md#pipe-element</remarks>
    private static bool PipeObjectIsStraightEdge(Api7Bridge bridge, object raw)
    {
        try
        {
            return bridge.TransferTo5(raw) is ksEdgeDefinition edge && edge.IsStraight();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>Refuses a diameter increase that would make the tube self-intersect on an arc.</summary>
    internal static void EnsurePipeDiameterFitsTrajectory(
        double newOuterMm, PipeExistingTrajectory trajectory)
    {
        if (trajectory.EdgeCount is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Траектория существующего трубчатого элемента не прочитана: проверить "
                + "самопересечение при увеличении наружного диаметра нечем. Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["failure"] = trajectory.Note });
        }

        if (trajectory.StraightUnconfirmed)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Прямизна траектории существующего трубчатого элемента не подтверждена чтением: "
                + "при увеличении наружного диаметра самопересечение не проверить. Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["straightness"] = "unconfirmed" });
        }

        if (trajectory.RadiiUnread)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Радиус дуги траектории существующего трубчатого элемента не прочитан: проверить "
                + "самопересечение при увеличении наружного диаметра нечем. Признак не изменён.",
                RetryPolicy.Never);
        }

        var tubeRadius = newOuterMm / 2d;
        foreach (var arcRadius in trajectory.ArcRadiiMm)
        {
            if (tubeRadius > arcRadius + 1e-6)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Радиус трубы больше радиуса дуги траектории: труба самопересекается. "
                    + "Признак не изменён.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["tube_radius_mm"] = tubeRadius,
                        ["arc_radius_mm"] = arcRadius,
                    });
            }
        }
    }

    /// <summary>Build the tube element by its sketch or one straight body edge.</summary>
    public PipeElementResult PipeElement(PipeElementCommand command)
    {
        ValidatePipeElementCommand(command);

        var document = RequireDocument(command.DocumentId);
        if (document.Kind != DocumentKind.Part)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Трубчатый элемент строится только в документе-детали: в сборке и чертеже эта "
                + "операция не выполняется. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = document.Kind.ToString() });
        }

        var applicationVersion = RequireApplication(document.ApplicationId).Version;
        if (!PipeElementAvailable(applicationVersion))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Трубчатый элемент требует КОМПАС v24 и новее: интерфейс IPipeElement проверен на v24 "
                + "и v25, а подключена версия «" + (applicationVersion ?? "не прочитана") + "». До "
                + "вызова признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["application_version"] = applicationVersion,
                    ["minimum_major_version"] = 24,
                });
        }

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is not IModelContainerTwin containerTwin)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "контейнер не отвечает "
                + "типизированному двойнику IModelContainer") + ". Трубчатый элемент недостижим. "
                + "Признак не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["bridge_failure"] = bridge.BridgeFailure });
        }

        IPipeElementsTwin pipes;
        try
        {
            pipes = containerTwin.get_PipeElements()
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "IModelContainer.PipeElements вернул null: коллекция трубчатых элементов "
                    + "недоступна. Признак не создавался.",
                    RetryPolicy.ReacquireContext);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IModelContainer.PipeElements не прочитался (" + ex.GetType().Name + ": "
                + ex.Message + "). Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        var trajectory = PipeTrajectoryFor(command, document, bridge);
        var outer = command.OuterDiameterMm;
        var inner = command.InnerDiameterMm ?? 0d;
        var resultCode = command.Operation switch
        {
            PipeElementOperation.NewBody => ksOperationResultEnum.ksOperationNewBody,
            PipeElementOperation.Cut => ksOperationResultEnum.ksOperationCut,
            PipeElementOperation.Union => ksOperationResultEnum.ksOperationUnion,
            _ => throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Неизвестная операция трубчатого элемента: " + command.Operation,
                RetryPolicy.Never),
        };

        var bodiesBefore = CountBodies(document);
        var stateBefore = PipePartStateOf(document);
        if (command.Operation != PipeElementOperation.NewBody)
        {
            if (bodiesBefore == 0)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Операция " + PipeOperationName(command.Operation) + " требует тело в детали: "
                    + "вырезать или объединять не из чего. Признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["body_count"] = bodiesBefore });
            }

            if (bodiesBefore > 1)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Деталь содержит несколько тел: область применения трубчатого элемента не входит "
                    + "в инструмент, и вырез или объединение по всем телам не измерялись. Признак не "
                    + "создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["body_count"] = bodiesBefore });
            }
        }

        var pipesBefore = SafePipeCount(pipes);
        if (pipesBefore is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Число трубчатых элементов до операции не прочитано: сравнить счётчик до/после "
                + "нечем. Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        var featuresBefore = CountFeatures(document);
        var facesBefore = ReadBodyFaceOccurrences(document);
        var beforeTree = TreeFeatureIdentities(document, KompasObjectTypes.PipeElement);
        var volumeBefore = stateBefore.Volume;
        var revisionAtStart = document.Revision;
        IPipeElementTwin? pipe = null;
        string? pipeName = null;

        try
        {
            ClearKompasResult(document);
            pipe = pipes.Add();
            if (pipe is null)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "IModelContainer.PipeElements.Add() не отдал IPipeElement: признак не создавался.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?>
                    {
                        ["pipe_elements_before"] = pipesBefore,
                        ["pipe_elements_after"] = SafePipeCount(pipes),
                    });
            }

            pipeName = SafePipeName(pipe);
            pipe.set_Trajectory(trajectory.Value);
            pipe.set_Diameter(outer);
            pipe.set_Diameter2(inner);
            pipe.set_BuildingType((ksPipeBuildingType)PipeBuildingTwoDiameters);
            pipe.set_OperationResult(resultCode);
            var updated = pipe.Update();
            if (!updated)
            {
                throw RefusePipeAfterMutation(
                    "pipe_not_built", "Update() трубчатого элемента вернул false", null, document,
                    pipes, pipe, pipeName, beforeTree, pipesBefore.Value, featuresBefore,
                    volumeBefore, bodiesBefore, stateBefore.FaceCount, revisionAtStart);
            }

            RebuildApi7AndSettle(container, document);
            BumpRevision(document, "pipe_element");
            var entity = FindNewTreeFeature(document, KompasObjectTypes.PipeElement, beforeTree)
                         ?? (pipeName is null ? null
                             : FindUniqueTreeEntity(document, pipeName, KompasObjectTypes.PipeElement));
            var featureReference = References.Register("feature", document.Id, document.Revision,
                entity ?? (object)pipe);
            if (entity is not null)
            {
                RequireNoFeatureError(document, entity, featureReference.Id, "Трубчатый элемент");
            }
            else
            {
                RequireNoApi7FeatureError(document, pipe as IModelObject, featureReference.Id,
                    "Трубчатый элемент");
            }

            var building = SafeInt(() => (int)pipe.get_BuildingType());
            var result = SafeInt(() => (int)pipe.get_OperationResult());
            var diameterReadBack = SafeDouble(() => pipe.get_Diameter());
            var diameter2ReadBack = SafeDouble(() => pipe.get_Diameter2());
            var pathLength = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM));
            var stateAfter = PipePartStateOf(document);
            var volumeAfter = stateAfter.Volume;
            var facesAfter = ReadBodyFaceOccurrences(document);
            var faces = PipeFaceDiameters(facesBefore, facesAfter, outer, inner);
            var pipesAfter = SafePipeCount(pipes);

            var volumeDelta = volumeBefore is double was && volumeAfter is double now
                ? now - was
                : (double?)null;
            var materialMoved = BodyChangePolicy.VolumeMoved(volumeDelta, volumeBefore);
            if (volumeDelta is double delta
                && command.Operation == PipeElementOperation.NewBody && delta <= 0)
            {
                throw RefusePipeAfterMutation(
                    "pipe_not_applied", "новое тело не добавило материала", null, document,
                    pipes, pipe, pipeName, beforeTree, pipesBefore.Value, featuresBefore,
                    volumeBefore, bodiesBefore, stateBefore.FaceCount, revisionAtStart);
            }

            if (volumeDelta is double cutDelta
                && command.Operation == PipeElementOperation.Cut && cutDelta >= 0)
            {
                throw RefusePipeAfterMutation(
                    "pipe_not_applied", "вырез не снял материал", null, document,
                    pipes, pipe, pipeName, beforeTree, pipesBefore.Value, featuresBefore,
                    volumeBefore, bodiesBefore, stateBefore.FaceCount, revisionAtStart);
            }

            if (volumeDelta is double unionDelta
                && command.Operation == PipeElementOperation.Union && unionDelta <= 0)
            {
                throw RefusePipeAfterMutation(
                    "pipe_not_applied", "объединение не добавило материала", null, document,
                    pipes, pipe, pipeName, beforeTree, pipesBefore.Value, featuresBefore,
                    volumeBefore, bodiesBefore, stateBefore.FaceCount, revisionAtStart);
            }

            var singleEdge = trajectory.EdgeCount == 1;
            var clientExpected = command.ExpectedVolumeMm3;
            double? ownExpected = null;
            if (clientExpected is null && command.Operation == PipeElementOperation.NewBody
                && volumeBefore is double beforeVolume)
            {
                var measuredPath = pathLength ?? trajectory.LengthMm;
                ownExpected = beforeVolume + PipeElementExpectedVolume(outer, inner, measuredPath);
            }

            var expectedAfter = clientExpected ?? ownExpected;

            var checks = new List<NamedCheck>
            {
                new("pipe_feature_read",
                    building is not null && result is not null && diameterReadBack is not null
                    && diameter2ReadBack is not null && pathLength is not null,
                    Observed: $"D1={Num(diameterReadBack)}, D2={Num(diameter2ReadBack)}, "
                        + $"building={PipeBuildingTypeName(building)}, "
                        + $"result={PipeOperationResultName(result)}, path={Num(pathLength)}",
                    Expected: "диаметры, режим, результат и длина траектории прочитаны с признака"),
                new("pipe_building_type_two_diameters", building == PipeBuildingTwoDiameters,
                    Observed: PipeBuildingTypeName(building),
                    Expected: PipeBuildingTypeName(PipeBuildingTwoDiameters)),
                new("pipe_operation_result", result == (int)resultCode,
                    Observed: PipeOperationResultName(result),
                    Expected: PipeOperationResultName((int)resultCode)),
                new("pipe_diameters_read_back",
                    diameterReadBack is double d1 && diameter2ReadBack is double d2
                    && Math.Abs(d1 - outer) <= PipeDiameterToleranceMm
                    && Math.Abs(d2 - inner) <= PipeDiameterToleranceMm,
                    Observed: $"D1={Num(diameterReadBack)}, D2={Num(diameter2ReadBack)}",
                    Expected: $"D1={Num(outer)}, D2={Num(inner)}"),
                new("pipe_path_length", pathLength is double length
                    && Math.Abs(length - trajectory.LengthMm) <= PipePathToleranceMm,
                    Observed: Num(pathLength),
                    Expected: Num(trajectory.LengthMm)),
                new("pipe_face_diameters",
                    faces.OuterPresent && (inner <= 0 ? faces.InnerAbsent : faces.InnerPresent),
                    Observed: "круговые рёбра новых граней: " + DiametersText(faces),
                    Expected: inner <= 0
                        ? "наружный диаметр " + Num(outer) + ", внутреннего нет"
                        : "наружный " + Num(outer) + " и внутренний " + Num(inner)),
                new("body_count_outcome", command.Operation switch
                    {
                        PipeElementOperation.NewBody => stateAfter.BodyCount == bodiesBefore + 1,
                        PipeElementOperation.Cut => stateAfter.BodyCount > 0,
                        PipeElementOperation.Union => stateAfter.BodyCount >= bodiesBefore,
                        _ => false,
                    },
                    Observed: "тел " + bodiesBefore + " → " + stateAfter.BodyCount,
                    Expected: command.Operation switch
                    {
                        PipeElementOperation.NewBody => "новое тело добавляет ровно одно",
                        PipeElementOperation.Cut => "после выреза тело остаётся",
                        PipeElementOperation.Union => "объединение не уменьшает число тел",
                        _ => "исход операции назван",
                    }),
            };

            var unverified = new List<string>();
            if (volumeDelta is null)
            {
                unverified.Add("volume_not_read — объём до или после операции не прочитан, "
                    + "направление изменения не проверено");
            }
            else if (materialMoved)
            {
                checks.Add(new NamedCheck("volume_direction",
                    command.Operation == PipeElementOperation.Cut ? volumeDelta < 0 : volumeDelta > 0,
                    Observed: Num(volumeBefore) + " → " + Num(volumeAfter) + " (" + Num(volumeDelta) + ")",
                    Expected: command.Operation == PipeElementOperation.Cut
                        ? "объём уменьшился (вырез)"
                        : "объём вырос (добавление материала)"));
            }

            var checksBeforeVolume = checks.Count;
            DeclaredExpectationOutcome? volumeVerdict = null;
            if (clientExpected is double declaredExpected)
            {
                volumeVerdict = EvaluatePipeVolume(declaredExpected, volumeAfter,
                    ownCalculation: false, edgeCount: null,
                    rereadMm3: () => PipePartStateOf(document).Volume);
            }
            else if (ownExpected is double own)
            {
                volumeVerdict = EvaluatePipeVolume(own, volumeAfter,
                    ownCalculation: true, edgeCount: trajectory.EdgeCount);
            }

            if (volumeVerdict is { } verdict)
            {
                if (verdict.IsConfirmed || verdict.IsNotConfirmed)
                {
                    checks.Add(DeclaredExpectation.Check("volume_matches_calculation", verdict));
                }

                if (verdict.IsNotConfirmed)
                {
                    unverified.Add(DeclaredExpectation.NotConfirmedReason("объём после операции", verdict));
                }
                else if (verdict.IsUnverifiable)
                {
                    unverified.Add(DeclaredExpectation.UnverifiableReason("объём после операции", verdict));
                }
            }
            else
            {
                unverified.Add("volume_calculation_not_available — для этой операции расчёт "
                    + "объёма не точен без длины пересечения; подтверждены только диаметры, длина "
                    + "траектории, число тел и направление изменения");
            }

            unverified.Add("dependent_features_not_enumerated — сохранность зависимых признаков "
                + "здесь не проверяется");

            var geometryLevel = checks.Take(checksBeforeVolume).All(check => check.Passed)
                                && volumeDelta is not null
                ? VerificationLevel.GeometryChecked
                : VerificationLevel.CallReturned;
            if (volumeVerdict is { } verdictForLevel)
            {
                geometryLevel = PipeVolumeLevel(geometryLevel, verdictForLevel);
            }

            var notes = new List<string>
            {
                "Траектория: " + trajectory.Source + ", длина " + Num(trajectory.LengthMm) + " мм",
                "Область применения: " + (command.Operation == PipeElementOperation.NewBody
                    ? "новое тело, без привязки к существующим телам"
                    : "единственное тело детали"),
            };
            if (!singleEdge && command.Operation == PipeElementOperation.NewBody)
            {
                notes.Add("На цепочке из нескольких рёбер ядро строит трубу приближённо: собственный "
                    + "расчёт объёма сверяется с допуском 0.5% (измерено на v24 и v25), а "
                    + "expected_volume_mm3, заданный клиентом, — общим допуском проекта");
            }
            if (command.EdgeRefs is { Count: 1 })
            {
                notes.Add("Ребро тела: траектория подтверждена замером на v24 и v25 для нового тела");
            }

            return new PipeElementResult(
                ToDto(featureReference, "pipe element"),
                PipeOperationName(command.Operation),
                PipeBuildingTypeName(building),
                PipeOperationResultName(result),
                outer,
                inner,
                pathLength ?? trajectory.LengthMm,
                expectedAfter,
                volumeBefore,
                volumeAfter,
                volumeDelta,
                bodiesBefore,
                stateAfter.BodyCount,
                stateBefore.FaceCount,
                facesAfter.Count,
                pipesBefore.Value,
                pipesAfter ?? pipesBefore.Value,
                faces.OuterDiameters,
                faces.InnerDiameters,
                new VerificationDto(
                    geometryLevel,
                    checks,
                    unverified),
                notes,
                Warnings: volumeVerdict is { } warningVerdict
                    ? DeclaredExpectation.Warnings(warningVerdict)
                    : null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw RefusePipeAfterMutation(
                "pipe_api7_com_failure", "вызов API7 после создания признака прервался", ex, document,
                pipes, pipe, pipeName, beforeTree, pipesBefore.Value, featuresBefore,
                volumeBefore, bodiesBefore, stateBefore.FaceCount, revisionAtStart);
        }
    }

    private PipeTrajectorySource PipeTrajectoryFor(
        PipeElementCommand command, DocumentEntry document, Api7Bridge bridge)
    {
        if (command.EdgeRefs is { Count: 1 } edgeRefs)
        {
            var stored = References.Require(edgeRefs[0], document.Id, document.Revision);
            if (stored.Kind != "edge")
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Поле edge_refs требует ребро тела, а '{edgeRefs[0]}' указывает на {stored.Kind}. "
                    + "Признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            var edge = AsInterface<ksEdgeDefinition>(stored.Payload)
                ?? throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Ссылка edge_refs не разворачивается в ребро. Признак не создавался.",
                    RetryPolicy.Never);
            if (!edge.IsLineSeg())
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Ребро тела как траектория подтверждено только для ПРЯМОГО ребра; дуговое ребро "
                    + "не измерялось. Признак не создавался.",
                    RetryPolicy.Never);
            }

            var transferred = bridge.TransferTo7(edge);
            if (transferred is null)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Ребро тела не перенесено в API7: подать его в Trajectory нечем. Признак не "
                    + "создавался.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["failure"] = bridge.BridgeFailure });
            }

            var length = edge.GetLength(1);
            if (!double.IsFinite(length) || length <= 0)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Длина ребра тела не прочитана: подтвердить траекторию нечем. Признак не создавался.",
                    RetryPolicy.ReacquireContext);
            }

            return new PipeTrajectorySource(transferred, length, 1, "ребро тела");
        }

        var target = RequireSketch(command.PathRef!);
        if (!string.Equals(target.Document.Id, document.Id, StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Эскиз траектории принадлежит другому документу: перенос между документами не "
                + "выполняется. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["sketch_document_id"] = target.Document.Id,
                });
        }

        var sketch7 = bridge.TransferTo7(target.Sketch) as ISketch;
        if (sketch7 is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Эскиз не перенесён в API7 как ISketch: траектория недостижима. Признак не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["failure"] = bridge.BridgeFailure });
        }

        object? rawEdges;
        try
        {
            rawEdges = sketch7.get_Edges(ksSketchEdgesTypeEnum.ksSketchEdgesFromCurves2D);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "ISketch.get_Edges отказал (" + ex.GetType().Name + ": " + ex.Message
                + "): траектория не прочитана. Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        var rawItems = PipeItems(rawEdges);
        if (rawItems.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Траектория пуста: в эскизе нет ни одной линии или дуги. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["path_ref"] = command.PathRef });
        }

        var edges = new List<IEdge>(rawItems.Count);
        var segments = new List<PipePathSegment>(rawItems.Count);
        var pathLength = 0d;
        for (var index = 0; index < rawItems.Count; index++)
        {
            if (rawItems[index] is not IEdge edge)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Элемент траектории не отвечает IEdge: траектория не проверена и не подана. "
                    + "Признак не создавался.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["element_index"] = index });
            }

            bool straight;
            bool arc;
            bool circle;
            try
            {
                straight = edge.IsStraight;
                arc = edge.IsArc;
                circle = edge.IsCircle;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Вид кривой траектории не прочитан: " + ex.GetType().Name + ". Признак не создавался.",
                    RetryPolicy.ReacquireContext);
            }

            if (circle)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Замкнутая траектория не входит в профиль part-ops-v1 и не измерялась как режим "
                    + "инструмента. Признак не создавался.",
                    RetryPolicy.Never);
            }

            if (!straight && !arc)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Траектория содержит кривую, отличную от линии или дуги: такие кривые не "
                    + "измерялись. Признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["element_index"] = index });
            }

            if (arc)
            {
                var radius = PipeArcRadius(edge);
                if (radius is null)
                {
                    throw new KompasContractException(
                        ErrorCodes.CapabilityUnavailable,
                        "Радиус дуги траектории не прочитан: проверить самопересечение трубы нечем. "
                        + "Признак не создавался.",
                        RetryPolicy.ReacquireContext);
                }

                if (OuterRadius(command) > radius.Value + 1e-6)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Радиус трубы больше радиуса дуги траектории: труба самопересекается, и "
                        + "измеренный объём не совпал с площадью кольца на длину. Признак не создавался.",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["tube_radius_mm"] = OuterRadius(command),
                            ["arc_radius_mm"] = radius.Value,
                        });
                }
            }

            if (!edge.GetPoint(true, out var x1, out var y1, out var z1)
                || !edge.GetPoint(false, out var x2, out var y2, out var z2))
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Концы ребра траектории не прочитаны: связность не проверить. Признак не "
                    + "создавался.",
                    RetryPolicy.ReacquireContext);
            }

            double length;
            try
            {
                length = edge.GetLength(ksLengthUnitsEnum.ksLUnMM);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Длина участка траектории не прочитана: " + ex.GetType().Name + ". Признак не создавался.",
                    RetryPolicy.ReacquireContext);
            }

            if (!double.IsFinite(length) || length <= 0)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Длина участка траектории не положительна или не прочитана. Признак не создавался.",
                    RetryPolicy.ReacquireContext);
            }

            edges.Add(edge);
            segments.Add(new PipePathSegment(new[] { x1, y1, z1 }, new[] { x2, y2, z2 }));
            pathLength += length;
        }

        var topology = PipePathTopology(segments);
        if (topology == PipePathVerdict.Closed)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Замкнутая траектория не входит в профиль part-ops-v1 и не измерялась как режим "
                + "инструмента. Признак не создавался.",
                RetryPolicy.Never);
        }

        if (topology != PipePathVerdict.Open)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Траектория должна быть одной связной незамкнутой цепочкой рёбер: несколько "
                + "несвязных кривых и разветвления не строятся (измерено: Update=false без "
                + "материала). Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["topology"] = topology.ToString() });
        }

        return new PipeTrajectorySource(edges.Select(edge => (object)edge).ToArray(), pathLength,
            edges.Count, "эскиз");
    }

    private enum PipePathVerdict
    {
        Open,
        Closed,
        Disconnected,
        Branch,
        Degenerate,
    }

    private static double OuterRadius(PipeElementCommand command) => command.OuterDiameterMm / 2d;

    private static double? PipeArcRadius(IEdge edge)
    {
        try
        {
            var curve = edge.MathCurve as IMathCurve3D;
            var radius = curve?.Radius;
            return radius is double value && double.IsFinite(value) && value > 0 ? value : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static PipePathVerdict PipePathTopology(IReadOnlyList<PipePathSegment> segments)
    {
        if (segments.Count == 0)
        {
            return PipePathVerdict.Degenerate;
        }

        var nodes = new List<double[]>();
        var adjacency = new Dictionary<int, int>();
        int NodeOf(double[] point)
        {
            for (var index = 0; index < nodes.Count; index++)
            {
                if (PipePointDistance(point, nodes[index]) <= PipeVertexToleranceMm)
                {
                    return index;
                }
            }

            nodes.Add(point);
            adjacency[nodes.Count - 1] = 0;
            return nodes.Count - 1;
        }

        foreach (var segment in segments)
        {
            var start = NodeOf(segment.Start);
            var end = NodeOf(segment.End);
            if (start == end)
            {
                return PipePathVerdict.Closed;
            }

            adjacency[start]++;
            adjacency[end]++;
        }

        if (adjacency.Values.Any(degree => degree > 2))
        {
            return PipePathVerdict.Branch;
        }

        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(0);
        visited.Add(0);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var segment in segments)
            {
                var start = NodeOf(segment.Start);
                var end = NodeOf(segment.End);
                if (start == current && visited.Add(end))
                {
                    queue.Enqueue(end);
                }
                else if (end == current && visited.Add(start))
                {
                    queue.Enqueue(start);
                }
            }
        }

        if (visited.Count != nodes.Count)
        {
            return PipePathVerdict.Disconnected;
        }

        var degreeOne = adjacency.Values.Count(degree => degree == 1);
        var degreeTwo = adjacency.Values.Count(degree => degree == 2);
        if (degreeOne == 2 && degreeTwo == nodes.Count - 2 && segments.Count == nodes.Count - 1)
        {
            return PipePathVerdict.Open;
        }

        if (degreeTwo == nodes.Count && segments.Count == nodes.Count)
        {
            return PipePathVerdict.Closed;
        }

        return PipePathVerdict.Branch;
    }

    private static double PipePointDistance(double[] left, double[] right)
    {
        var dx = left[0] - right[0];
        var dy = left[1] - right[1];
        var dz = left[2] - right[2];
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static IReadOnlyList<object> PipeItems(object? raw)
    {
        if (raw is null)
        {
            return Array.Empty<object>();
        }

        if (raw is Array array)
        {
            return array.Cast<object?>().Where(item => item is not null).Select(item => item!).ToArray();
        }

        return new[] { raw };
    }

    private sealed record PipeFaceReading(
        IReadOnlyList<double> OuterDiameters,
        IReadOnlyList<double> InnerDiameters,
        bool OuterPresent,
        bool InnerPresent,
        bool InnerAbsent,
        int NewFaceCount);

    private static PipeFaceReading PipeFaceDiameters(
        IReadOnlyList<BodyFaceOccurrence> before, IReadOnlyList<BodyFaceOccurrence> after,
        double outer, double inner)
    {
        var known = before.Where(face => face.Identity is not null)
            .Select(face => face.Identity!)
            .ToHashSet(StringComparer.Ordinal);
        var radii = new List<double>();
        var newFaceCount = 0;
        foreach (var face in after)
        {
            if (face.Identity is null || known.Contains(face.Identity))
            {
                continue;
            }

            newFaceCount++;
            try
            {
                if (face.Face.EdgeCollection() is not ksEdgeCollection edges)
                {
                    continue;
                }

                for (var index = 0; index < edges.GetCount(); index++)
                {
                    if (AsInterface<ksEdgeDefinition>(edges.GetByIndex(index)) is not { } edge)
                    {
                        continue;
                    }

                    if (CircleEdgeParams(edge).RadiusMm is double radius && radius > 0)
                    {
                        radii.Add(radius);
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // A face whose edges cannot be walked stays in the measurement as "no radius".
            }
        }

        var distinct = radii
            .Select(radius => Math.Round(radius * 2d, 6))
            .Distinct()
            .OrderBy(value => value)
            .ToArray();
        var outerDiameter = outer;
        var innerDiameter = inner;
        var outerMatches = distinct
            .Where(diameter => Math.Abs(diameter - outerDiameter) <= PipeDiameterToleranceMm)
            .ToArray();
        var innerMatches = innerDiameter > 0
            ? distinct.Where(diameter => Math.Abs(diameter - innerDiameter) <= PipeDiameterToleranceMm).ToArray()
            : Array.Empty<double>();
        var innerAbsent = innerDiameter <= 0
            || !distinct.Any(diameter => Math.Abs(diameter - innerDiameter) <= PipeDiameterToleranceMm);
        return new PipeFaceReading(
            outerMatches,
            innerMatches,
            outerMatches.Length > 0,
            innerMatches.Length > 0,
            innerAbsent,
            newFaceCount);
    }

    /// <summary>Every circular-edge diameter of the given faces, rounded and sorted, as one set.</summary>
    /// <remarks>INVARIANT: an edit's confirmation is compared with this set taken BEFORE the edit: a
    /// diameter that already existed then cannot prove that the edited face received it. History:
    /// docs/decisions/part-ops.md#pipe-element</remarks>
    private static double[] PipeBodyDiameters(IReadOnlyList<BodyFaceOccurrence> faces)
    {
        var radii = new List<double>();
        foreach (var face in faces)
        {
            try
            {
                if (face.Face.EdgeCollection() is not ksEdgeCollection edges)
                {
                    continue;
                }

                for (var index = 0; index < edges.GetCount(); index++)
                {
                    if (AsInterface<ksEdgeDefinition>(edges.GetByIndex(index)) is not { } edge)
                    {
                        continue;
                    }

                    if (CircleEdgeParams(edge).RadiusMm is double radius && radius > 0)
                    {
                        radii.Add(radius);
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // A face whose edges cannot be walked contributes no diameter.
            }
        }

        return radii
            .Select(radius => Math.Round(radius * 2d, 6))
            .Distinct()
            .OrderBy(value => value)
            .ToArray();
    }

    private PipePartState PipePartStateOf(DocumentEntry document)
    {
        var snapshots = ReadBodySnapshots(document.PartNow());
        double? volume;
        if (snapshots.Count == 0)
        {
            volume = 0d;
        }
        else if (snapshots.Any(snapshot => snapshot.Volume is null))
        {
            volume = null;
        }
        else
        {
            volume = snapshots.Sum(snapshot => snapshot.Volume!.Value);
        }

        return new PipePartState(volume, snapshots.Count, ReadBodyFaceOccurrences(document).Count);
    }

    private static int? SafePipeCount(IPipeElementsTwin pipes)
    {
        try
        {
            return pipes.get_Count();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static string? SafePipeName(IPipeElementTwin? pipe)
    {
        if (pipe is null)
        {
            return null;
        }

        try
        {
            var name = pipe.get_Name();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static string DiametersText(PipeFaceReading faces) =>
        "наружные=[" + string.Join(",", faces.OuterDiameters.Select(value => Num(value)))
        + "], внутренние=[" + string.Join(",", faces.InnerDiameters.Select(value => Num(value))) + "]";

    private IPipeElementTwin? FindPipeElement(DocumentEntry document, ksEntity entity, out string? note)
    {
        note = null;
        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is not IModelContainerTwin containerTwin)
        {
            note = "IModelContainer не отвечает типизированному двойнику";
            return null;
        }

        IPipeElementsTwin? pipes;
        try
        {
            pipes = containerTwin.get_PipeElements();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            note = "PipeElements не прочитан: " + ex.GetType().Name;
            return null;
        }

        if (pipes is null)
        {
            note = "PipeElements вернул null";
            return null;
        }

        try
        {
            var count = pipes.get_Count();
            IPipeElementTwin? named = null;
            var namedMatches = 0;
            for (var index = 0; index < count; index++)
            {
                var candidate = pipes.get_PipeElement(index);
                if (candidate is null)
                {
                    continue;
                }

                if (string.Equals(SafePipeName(candidate), entity.name, StringComparison.Ordinal))
                {
                    named = candidate;
                    namedMatches++;
                }
            }

            if (namedMatches == 1)
            {
                return named;
            }

            if (namedMatches > 1)
            {
                note = "в PipeElements " + namedMatches + " элементов с именем «" + entity.name + "»";
                return null;
            }

            if (count == 1)
            {
                note = "признак не сопоставлен по имени, но трубчатый элемент один";
                return pipes.get_PipeElement(0);
            }

            note = "в PipeElements нет элемента с именем «" + entity.name + "» (всего " + count + ")";
            return null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            note = "PipeElements не перечислен: " + ex.GetType().Name;
            return null;
        }
    }

    /// <summary>Read the tube parameters from the live API7 collection by the feature's name.</summary>
    private PipeDto? ReadPipeFeature(DocumentEntry document, ksEntity entity, out string? note)
    {
        var pipe = FindPipeElement(document, entity, out note);
        if (pipe is null)
        {
            return null;
        }

        var outer = SafeDouble(() => pipe.get_Diameter());
        var inner = SafeDouble(() => pipe.get_Diameter2());
        var building = SafeInt(() => (int)pipe.get_BuildingType());
        var result = SafeInt(() => (int)pipe.get_OperationResult());
        var path = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM));
        if (outer is null || inner is null || building is null || result is null || path is null)
        {
            note = (note is null ? string.Empty : note + "; ")
                + "часть параметров не прочитана: D1=" + Num(outer) + ", D2=" + Num(inner)
                + ", building=" + PipeBuildingTypeName(building) + ", result=" + PipeOperationResultName(result)
                + ", path=" + Num(path);
        }
        else if (path is <= 0d)
        {
            var state = PipePartStateOf(document);
            var material = state.Volume is double volume && volume <= 1e-9
                ? "материала нет"
                : "объём " + Num(state.Volume) + " мм³";
            note = (note is null ? string.Empty : note + "; ")
                + "траектория потеряна: длина траектории " + Num(path) + " мм, " + material
                + ", тел " + state.BodyCount
                + "; удалите признак и создайте заново или не правьте траекторию удалением и добавлением";
        }

        return new PipeDto(
            outer,
            inner,
            PipeBuildingTypeName(building),
            PipeOperationResultName(result),
            path);
    }

    /// <summary>Fields of other families set in a tube edit, except the trajectory-replacement fields.</summary>
    private static List<string> PipeForeignFields(UpdateFeatureCommand command)
    {
        var names = ForeignFamilyFields(command);
        names.Remove("edge_refs");
        names.Remove("sketch_ref");

        void Add(string name, bool present)
        {
            if (present && !names.Contains(name))
            {
                names.Add(name);
            }
        }

        Add("pattern", command.Pattern is not null);
        Add("expected_bbox_mm", command.ExpectedBboxMm is not null);
        Add("base_face_ref", command.BaseFaceRef is not null);
        Add("base_plane", command.BasePlane is not null);
        Add("reverse", command.Reverse is not null);
        Add("draft_angle_deg", command.DraftAngleDeg is not null);
        Add("symmetric", command.Symmetric is not null);
        Add("side", command.Side is not null);
        Add("segment_index", command.SegmentIndex is not null);
        Add("initial_border_ref", command.InitialBorderRef is not null);
        Add("final_border_ref", command.FinalBorderRef is not null);
        Add("nominal_diameter_mm", command.NominalDiameterMm is not null);
        Add("pitch_mm", command.PitchMm is not null);
        Add("length_mm", command.LengthMm is not null);
        Add("auto_diameter", command.AutoDiameter is not null);
        Add("auto_length", command.AutoLength is not null);
        Add("left_hand", command.LeftHand is not null);
        return names;
    }

    private UpdateFeatureResult UpdatePipeElement(
        DocumentEntry document,
        ksEntity entity,
        UpdateFeatureCommand command,
        int featuresBefore,
        FeatureState stateBefore)
    {
        var applicationVersion = RequireApplication(document.ApplicationId).Version;
        if (!PipeElementAvailable(applicationVersion))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Правка трубчатого элемента требует КОМПАС v24 и новее: подключена версия «"
                + (applicationVersion ?? "не прочитана") + "». Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["application_version"] = applicationVersion,
                    ["minimum_major_version"] = 24,
                });
        }

        var foreign = PipeForeignFields(command);
        if (foreign.Count > 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Правка трубчатого элемента принимает только outer_diameter_mm и inner_diameter_mm; "
                + "в вызове заданы поля других семейств: " + string.Join(", ", foreign)
                + ". Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["family"] = PipeFamily,
                    ["foreign_fields"] = foreign,
                    ["allowed_fields"] = new[] { "outer_diameter_mm", "inner_diameter_mm" },
                });
        }

        if (command.PathRef is not null || command.SketchRef is not null || command.EdgeRefs is not null)
        {
            throw PipeTrajectoryEditRefusal();
        }

        if (command.OuterDiameterMm is null && command.InnerDiameterMm is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Правка трубчатого элемента требует outer_diameter_mm или inner_diameter_mm: "
                + "других меняемых параметров у него нет. Признак не изменён.",
                RetryPolicy.Never);
        }

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is not IModelContainerTwin containerTwin)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "контейнер не отвечает "
                + "типизированному двойнику IModelContainer") + ". Правка трубчатого элемента "
                + "недоступна. Признак не изменён.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["bridge_failure"] = bridge.BridgeFailure });
        }

        IPipeElementsTwin? pipes;
        try
        {
            pipes = containerTwin.get_PipeElements();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            pipes = null;
            _ = ex;
        }

        if (pipes is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IModelContainer.PipeElements недоступна: правка трубчатого элемента невозможна. "
                + "Признак не изменён.",
                RetryPolicy.ReacquireContext);
        }

        var pipe = FindPipeElement(document, entity, out var pipeNote);
        if (pipe is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Трубчатый элемент признака не найден в PipeElements: " + (pipeNote ?? "причина не названа")
                + ". Признак не изменён.",
                RetryPolicy.ReacquireContext);
        }

        var pipeName = SafePipeName(pipe);
        var buildingBefore = SafeInt(() => (int)pipe.get_BuildingType());
        if (buildingBefore != PipeBuildingTwoDiameters)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Режим построения трубчатого элемента не прочитан или не является режимом двух "
                + "диаметров (" + PipeBuildingTypeName(buildingBefore) + "): правка диаметров "
                + "такого признака не входит. Признак не изменён.",
                RetryPolicy.Never);
        }

        var currentOuter = SafeDouble(() => pipe.get_Diameter());
        var currentInner = SafeDouble(() => pipe.get_Diameter2());
        if (currentOuter is null || currentInner is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Текущие диаметры трубчатого элемента не прочитаны: новую пару диаметров нельзя "
                + "сверить с моделью. Признак не изменён.",
                RetryPolicy.ReacquireContext);
        }

        var newOuter = command.OuterDiameterMm ?? currentOuter.Value;
        var newInner = command.InnerDiameterMm ?? currentInner.Value;
        if (!double.IsFinite(newOuter) || newOuter <= 0 || !double.IsFinite(newInner) || newInner < 0
            || newInner >= newOuter)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Диаметры обязаны быть: наружный положительным, внутренний неотрицательным и "
                + "меньше наружного. Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["outer_diameter_mm"] = newOuter,
                    ["inner_diameter_mm"] = newInner,
                });
        }

        var changed = Math.Abs(newOuter - currentOuter.Value) > 1e-9
                      || Math.Abs(newInner - currentInner.Value) > 1e-9;
        var trajectoryRead = ReadPipeTrajectory(pipe, bridge);
        if (changed && newOuter > currentOuter.Value + 1e-9)
        {
            EnsurePipeDiameterFitsTrajectory(newOuter, trajectoryRead);
        }

        var resultBefore = SafeInt(() => (int)pipe.get_OperationResult());
        var pathBefore = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM));
        var facesBefore = ReadBodyFaceOccurrences(document);
        var diametersBeforeEdit = PipeBodyDiameters(facesBefore);
        var modelBefore = PipePartStateOf(document);
        var pipesBefore = SafePipeCount(pipes);
        var beforeTree = TreeFeatureIdentities(document, KompasObjectTypes.PipeElement);
        var revisionAtStart = document.Revision;
        try
        {
            ClearKompasResult(document);
            pipe.set_Diameter(newOuter);
            pipe.set_Diameter2(newInner);
            var updated = pipe.Update();
            if (!updated)
            {
                throw RefusePipeAfterMutation(
                    "pipe_update_not_built", "Update() трубчатого элемента вернул false", null, document,
                    pipes, pipe, pipeName, beforeTree, pipesBefore ?? 0, featuresBefore,
                    modelBefore.Volume, modelBefore.BodyCount, facesBefore.Count, revisionAtStart);
            }

            RebuildApi7AndSettle(container, document);
            BumpRevision(document, "pipe.update");
            var buildingAfter = SafeInt(() => (int)pipe.get_BuildingType());
            var resultAfter = SafeInt(() => (int)pipe.get_OperationResult());
            var outerAfter = SafeDouble(() => pipe.get_Diameter());
            var innerAfter = SafeDouble(() => pipe.get_Diameter2());
            var pathAfter = SafeDouble(() => pipe.GetPathLength(ksLengthUnitsEnum.ksLUnMM));
            var modelAfter = PipePartStateOf(document);
            var facesAfter = ReadBodyFaceOccurrences(document);
            // A diameter edit changes the SAME faces, not new ones: measure all faces after the rebuild.
            var faces = changed
                ? PipeFaceDiameters(Array.Empty<BodyFaceOccurrence>(), facesAfter, newOuter, newInner)
                : new PipeFaceReading(Array.Empty<double>(), Array.Empty<double>(), false, false, true, 0);
            var volumeDelta = modelBefore.Volume is double before && modelAfter.Volume is double after
                ? after - before
                : (double?)null;
            var moved = BodyChangePolicy.VolumeMoved(volumeDelta, modelBefore.Volume);
            var readBackOk = buildingAfter == PipeBuildingTwoDiameters
                && resultAfter == resultBefore
                && outerAfter is double outerNow
                && innerAfter is double innerNow
                && pathAfter is double pathNow
                && Math.Abs(outerNow - newOuter) <= PipeDiameterToleranceMm
                && Math.Abs(innerNow - newInner) <= PipeDiameterToleranceMm
                && pathBefore is double pathWas
                && Math.Abs(pathNow - pathWas) <= PipePathToleranceMm;
            if (changed && volumeDelta is not null && !moved)
            {
                throw RefusePipeAfterMutation(
                    "pipe_update_not_applied", "изменение диаметров не изменило объём", null, document,
                    pipes, pipe, pipeName, beforeTree, pipesBefore ?? 0, featuresBefore,
                    modelBefore.Volume, modelBefore.BodyCount, facesBefore.Count, revisionAtStart);
            }

            if (!readBackOk)
            {
                throw RefusePipeAfterMutation(
                    "pipe_update_not_applied", "записанные диаметры не подтверждены чтением", null,
                    document, pipes, pipe, pipeName, beforeTree, pipesBefore ?? 0,
                    featuresBefore, modelBefore.Volume, modelBefore.BodyCount, facesBefore.Count,
                    revisionAtStart);
            }

            var preExistingDiameters = new List<string>();
            if (changed)
            {
                if (Math.Abs(newOuter - currentOuter.Value) > 1e-9
                    && diametersBeforeEdit.Any(diameter =>
                        Math.Abs(diameter - newOuter) <= PipeDiameterToleranceMm))
                {
                    preExistingDiameters.Add("наружный " + Num(newOuter));
                }

                if (newInner > 0 && Math.Abs(newInner - currentInner.Value) > 1e-9
                    && diametersBeforeEdit.Any(diameter =>
                        Math.Abs(diameter - newInner) <= PipeDiameterToleranceMm))
                {
                    preExistingDiameters.Add("внутренний " + Num(newInner));
                }
            }

            var checks = new List<NamedCheck>
            {
                new("pipe_diameters_read_back",
                    Math.Abs((outerAfter ?? double.NaN) - newOuter) <= PipeDiameterToleranceMm
                    && Math.Abs((innerAfter ?? double.NaN) - newInner) <= PipeDiameterToleranceMm,
                    Observed: $"D1={Num(outerAfter)}, D2={Num(innerAfter)}",
                    Expected: $"D1={Num(newOuter)}, D2={Num(newInner)}"),
                new("pipe_building_type_read", buildingAfter == PipeBuildingTwoDiameters,
                    Observed: PipeBuildingTypeName(buildingAfter),
                    Expected: PipeBuildingTypeName(PipeBuildingTwoDiameters)),
                new("pipe_operation_result_unchanged", resultAfter == resultBefore,
                    Observed: PipeOperationResultName(resultAfter),
                    Expected: PipeOperationResultName(resultBefore)),
                new("pipe_path_length_unchanged",
                    pathBefore is double beforePath && pathAfter is double afterPath
                    && Math.Abs(beforePath - afterPath) <= PipePathToleranceMm,
                    Observed: Num(pathBefore) + " → " + Num(pathAfter),
                    Expected: "длина траектории не изменилась"),
                new("feature_identity_preserved", CountFeatures(document) == featuresBefore,
                    Observed: "признаков " + featuresBefore + " → " + CountFeatures(document),
                    Expected: "правка не создала и не удалила признак"),
            };

            if (changed && preExistingDiameters.Count == 0)
            {
                checks.Add(new NamedCheck("pipe_face_diameters",
                    faces.OuterPresent && (newInner <= 0 ? faces.InnerAbsent : faces.InnerPresent),
                    Observed: "круговые рёбра новых граней: " + DiametersText(faces),
                    Expected: newInner <= 0
                        ? "наружный диаметр " + Num(newOuter) + ", внутреннего нет"
                        : "наружный " + Num(newOuter) + " и внутренний " + Num(newInner)));
            }

            var unverified = new List<string>();
            if (preExistingDiameters.Count > 0)
            {
                unverified.Add("pipe_face_diameters_not_confirmed — диаметр "
                    + string.Join(" и ", preExistingDiameters) + " уже был в модели до правки: "
                    + "его появление после перестроения не доказывает, что новый диаметр получила "
                    + "правленная грань");
            }

            if (changed && volumeDelta is null)
            {
                unverified.Add("volume_not_read — объём до или после правки не прочитан, изменение "
                    + "не подтверждено числом");
            }
            else if (changed && moved)
            {
                checks.Add(new NamedCheck("volume_changed", moved,
                    Observed: Num(modelBefore.Volume) + " → " + Num(modelAfter.Volume),
                    Expected: "объём изменился"));
            }

            double? ownExpected = null;
            if (command.ExpectedVolumeMm3 is null && changed
                && resultBefore == (int)ksOperationResultEnum.ksOperationNewBody
                && modelBefore.Volume is double beforeVolume && pathAfter is double pathLength)
            {
                var oldArea = PipeElementArea(currentOuter.Value, currentInner.Value);
                var newArea = PipeElementArea(newOuter, newInner);
                ownExpected = beforeVolume + (newArea - oldArea) * pathLength;
            }

            var checksBeforeVolume = checks.Count;
            DeclaredExpectationOutcome? volumeVerdict = null;
            if (command.ExpectedVolumeMm3 is double declaredExpected)
            {
                volumeVerdict = EvaluatePipeVolume(declaredExpected, modelAfter.Volume,
                    ownCalculation: false, edgeCount: null,
                    rereadMm3: () => PipePartStateOf(document).Volume);
            }
            else if (ownExpected is double own)
            {
                volumeVerdict = EvaluatePipeVolume(own, modelAfter.Volume,
                    ownCalculation: true, edgeCount: trajectoryRead.EdgeCount);
            }

            if (volumeVerdict is { } verdict)
            {
                if (verdict.IsConfirmed || verdict.IsNotConfirmed)
                {
                    var check = DeclaredExpectation.Check("volume_matches_calculation", verdict);
                    if (ownExpected is not null && trajectoryRead.EdgeCount is > 1
                        && command.ExpectedVolumeMm3 is null)
                    {
                        check = check with
                        {
                            Expected = (check.Expected ?? string.Empty)
                                + " (цепочка строится ядром приближённо)",
                        };
                    }

                    checks.Add(check);
                }

                if (verdict.IsNotConfirmed)
                {
                    unverified.Add(DeclaredExpectation.NotConfirmedReason("объём после правки", verdict));
                }
                else if (verdict.IsUnverifiable)
                {
                    unverified.Add(DeclaredExpectation.UnverifiableReason("объём после правки", verdict));
                }
            }
            else
            {
                unverified.Add("volume_calculation_not_available — для этой операции расчёт объёма "
                    + "не точен; подтверждены диаметры, длина траектории, число тел и направление изменения");
            }

            unverified.Add("dependent_features_not_enumerated — сохранность зависимых признаков "
                + "здесь не проверяется");
            if (!changed)
            {
                unverified.Add("diameters_unchanged — запрошены те же диаметры; новая геометрия не "
                    + "проверялась, потому что её не должно было появиться");
            }

            var geometryLevel = checks.Take(checksBeforeVolume).All(check => check.Passed)
                                && (changed ? volumeDelta is not null && moved : true)
                ? VerificationLevel.GeometryChecked
                : VerificationLevel.CallReturned;
            if (volumeVerdict is { } verdictForLevel)
            {
                geometryLevel = PipeVolumeLevel(geometryLevel, verdictForLevel);
            }

            if (preExistingDiameters.Count > 0 && geometryLevel > VerificationLevel.StructureChecked)
            {
                geometryLevel = VerificationLevel.StructureChecked;
            }

            return new UpdateFeatureResult(
                ToDto(References.Require(command.FeatureRef, document.Id, document.Revision), stateBefore.Name),
                PipeFamily,
                CountFeatures(document) == featuresBefore,
                CountFeatures(document),
                modelBefore.Volume,
                modelAfter.Volume,
                null,
                null,
                new VerificationDto(
                    geometryLevel,
                    checks,
                    unverified),
                Warnings: volumeVerdict is { } warningVerdict
                    ? DeclaredExpectation.Warnings(warningVerdict)
                    : null,
                PipeReadBack: new PipeDto(
                    outerAfter,
                    innerAfter,
                    PipeBuildingTypeName(buildingAfter),
                    PipeOperationResultName(resultAfter),
                    pathAfter));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw RefusePipeAfterMutation(
                "pipe_update_api7_com_failure", "вызов API7 при правке трубчатого элемента прервался",
                ex, document, pipes, pipe, pipeName, beforeTree, pipesBefore ?? 0,
                featuresBefore, modelBefore.Volume, modelBefore.BodyCount, facesBefore.Count,
                revisionAtStart);
        }
    }

    private KompasContractException RefusePipeAfterMutation(
        string code, string message, Exception? failure, DocumentEntry document,
        IPipeElementsTwin pipes, IPipeElementTwin? pipe,
        string? pipeName, IReadOnlySet<string> beforeTree, int pipesBefore, int featuresBefore,
        double? volumeBefore, int bodiesBefore, int facesBefore, long revisionAtStart)
    {
        SettleAfterMutation(document);
        var revisionBefore = document.Revision;
        var revisionMovedBeforeHandler = !FailureNeedsRevisionBump(revisionAtStart, revisionBefore);
        var entity = (pipeName is null ? null
                         : FindUniqueTreeEntity(document, pipeName, KompasObjectTypes.PipeElement))
                     ?? FindNewTreeFeature(document, KompasObjectTypes.PipeElement, beforeTree)
                     ?? (pipeName is null ? null : FindUniqueTreeEntity(document, pipeName));
        if (entity is null && pipe is not null)
        {
            pipeName ??= SafePipeName(pipe);
            if (pipeName is not null)
            {
                entity = FindUniqueTreeEntity(document, pipeName, KompasObjectTypes.PipeElement)
                         ?? FindUniqueTreeEntity(document, pipeName);
            }
        }

        var bumped = false;
        if (FailureNeedsRevisionBump(revisionAtStart, document.Revision)
            && (pipe is not null || entity is not null))
        {
            BumpRevision(document, "pipe_element.failure");
            bumped = true;
        }

        var revisionOutcome = PipeRevisionOutcomeText(bumped, revisionMovedBeforeHandler);
        var featureRef = entity is null
            ? null
            : References.Register("feature", document.Id, document.Revision, entity).Id;
        var stateAfter = PipePartStateOf(document);
        var pipesAfter = SafePipeCount(pipes);
        var featuresAfter = CountFeatures(document);
        var facesAfter = ReadBodyFaceOccurrences(document).Count;
        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["message"] = message,
            ["exception_type"] = failure?.GetType().Name,
            ["exception_message"] = failure?.Message,
            ["feature_name"] = pipeName,
            ["feature_ref"] = featureRef,
            ["feature_left_in_tree"] = entity is not null,
            ["pipe_elements_before"] = pipesBefore,
            ["pipe_elements_after"] = pipesAfter,
            ["features_before"] = featuresBefore,
            ["features_after"] = featuresAfter,
            ["volume_before_mm3"] = volumeBefore,
            ["volume_after_mm3"] = stateAfter.Volume,
            ["bodies_before"] = bodiesBefore,
            ["bodies_after"] = stateAfter.BodyCount,
            ["faces_before"] = facesBefore,
            ["faces_after"] = facesAfter,
            ["revision_at_start"] = revisionAtStart,
            ["revision_before"] = revisionBefore,
            ["revision_after"] = document.Revision,
            ["revision_bumped"] = bumped,
            ["revision_outcome"] = revisionOutcome,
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
        var failureText = failure is null
            ? string.Empty
            : " (" + failure.GetType().Name + ": " + failure.Message + ")";
        var featureText = featureRef is null
            ? " Признак в дереве не найден."
            : " Признак остался в дереве: feature_ref " + featureRef
              + "; удалите его вызовом kompas_delete_feature и повторите вызов.";
        return new KompasContractException(
            code == "pipe_not_applied" || code == "pipe_update_not_applied"
                ? ErrorCodes.NoGeometryChange
                : ErrorCodes.GeometryFailed,
            "Трубчатый элемент: " + message + failureText + "." + featureText + " Тел " + bodiesBefore
            + "→" + stateAfter.BodyCount + ", объём " + Num(volumeBefore) + "→"
            + Num(stateAfter.Volume) + ", трубок " + pipesBefore + "→"
            + (pipesAfter?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано")
            + ". Ревизия " + revisionAtStart + "→" + document.Revision
            + " (" + revisionOutcome + ").",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: details);
    }
}
