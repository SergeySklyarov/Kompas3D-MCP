using System.Runtime.InteropServices;
using KompasMcp.Api5Adapter;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Input validation, refusal text, descriptions and the same-file source decision for
/// PART_FILLET_EXT.</summary>
/// <remarks>History: docs/decisions/part-ops.md#fillet-ext-implemented,
/// docs/decisions/part-ops.md#derived-implemented</remarks>
public class FilletExtTests
{
    private static FilletCommand Variable(params (double Position, double Radius)[] points) => new()
    {
        EdgeRefs = ["edge:a"],
        ExpectedRevision = 1,
        VariableRadius = points
            .Select(point => new FilletVariableRadiusPoint
            {
                PositionPercent = point.Position,
                RadiusMm = point.Radius,
            })
            .ToArray(),
    };

    private static FullFilletCommand Full(
        IReadOnlyList<string>? side1 = null,
        IReadOnlyList<string>? side2 = null,
        IReadOnlyList<string>? center = null) => new()
        {
            DocumentId = "doc",
            Side1FaceRefs = side1 ?? ["face:a"],
            Side2FaceRefs = side2 ?? ["face:b"],
            CenterFaceRefs = center ?? ["face:c"],
            ExpectedRevision = 1,
        };

    [Fact]
    public void RadiusChoice_RequiresExactlyOneOfRadiusAndPoints()
    {
        var both = Assert.Throws<KompasContractException>(() =>
            Api5Session.RequiresVariableRadius(Variable((0, 2), (100, 6)) with { RadiusMm = 2 }));
        Assert.Equal(ErrorCodes.InvalidArgument, both.Code);
        Assert.Contains("ровно одно", both.Message, StringComparison.Ordinal);

        var neither = Assert.Throws<KompasContractException>(() =>
            Api5Session.RequiresVariableRadius(new FilletCommand
            {
                EdgeRefs = ["edge:a"],
                ExpectedRevision = 1,
            }));
        Assert.Equal(ErrorCodes.InvalidArgument, neither.Code);
        Assert.Contains("ровно одно", neither.Message, StringComparison.Ordinal);

        Assert.False(Api5Session.RequiresVariableRadius(new FilletCommand
        {
            EdgeRefs = ["edge:a"],
            RadiusMm = 3,
            ExpectedRevision = 1,
        }));
        Assert.True(Api5Session.RequiresVariableRadius(Variable((0, 2), (100, 6))));
    }

    [Fact]
    public void VariableRadius_RejectsOnePointNonDistinctAndOutOfRange()
    {
        var one = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateVariableRadiusCommand(Variable((0, 2))));
        Assert.Contains("минимум две", one.Message, StringComparison.Ordinal);

        var duplicate = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateVariableRadiusCommand(Variable((0, 2), (0, 4), (100, 6))));
        Assert.Contains("одной позиции", duplicate.Message, StringComparison.Ordinal);

        var outside = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateVariableRadiusCommand(Variable((0, 2), (110, 6))));
        Assert.Contains("вне 0..100", outside.Message, StringComparison.Ordinal);

        var noEnd = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateVariableRadiusCommand(Variable((0, 2), (50, 4))));
        Assert.Contains("обоих концах", noEnd.Message, StringComparison.Ordinal);

        var twoEdges = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateVariableRadiusCommand(Variable((0, 2), (100, 6)) with
            {
                EdgeRefs = ["edge:a", "edge:b"],
            }));
        Assert.Contains("одного", twoEdges.Message, StringComparison.Ordinal);

        Api5Session.ValidateVariableRadiusCommand(Variable((0, 2), (50, 4), (100, 6)));
    }

    [Fact]
    public void FullFillet_RejectsEmptyDuplicateAndFaceSets()
    {
        var empty = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateFullFilletCommand(Full(side1: [])));
        Assert.Contains("пуста", empty.Message, StringComparison.Ordinal);

        var duplicate = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateFullFilletCommand(Full(side2: ["face:a"])));
        Assert.Contains("Одна и та же", duplicate.Message, StringComparison.Ordinal);

        var set = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateFullFilletCommand(Full(side1: ["face:a", "face:b"])));
        Assert.Contains("не входят", set.Message, StringComparison.Ordinal);

        Api5Session.ValidateFullFilletCommand(Full());
    }

    [Fact]
    public void EditRefusals_NameTheFeatureAndAdviseRecreate()
    {
        var variable = Api5Session.VariableRadiusEditRefusal();
        Assert.Equal(ErrorCodes.CapabilityUnavailable, variable.Code);
        Assert.Contains("переменным радиусом", variable.Message, StringComparison.Ordinal);
        Assert.Contains("Удалите", variable.Message, StringComparison.Ordinal);
        Assert.Contains("создайте заново", variable.Message, StringComparison.Ordinal);

        var full = Api5Session.FullFilletEditRefusal();
        Assert.Equal(ErrorCodes.CapabilityUnavailable, full.Code);
        Assert.Contains("Полное скругление", full.Message, StringComparison.Ordinal);
        Assert.Contains("Удалите", full.Message, StringComparison.Ordinal);
        Assert.Contains("создайте заново", full.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SameFileSeparateInsertion_IsAcceptedWhileMasterInstanceIsRejected()
    {
        Assert.Equal(Api5Session.DerivedSourceDecision.Accept, Api5Session.DecideDerivedSource(
            isInitial: false, sameFile: true, sameFileCount: 4, masterTotal: 3,
            ownerKnown: true, ownerMatches: false, exemplarsComplete: true));
        Assert.Equal(Api5Session.DerivedSourceDecision.MasterInstance, Api5Session.DecideDerivedSource(
            isInitial: false, sameFile: true, sameFileCount: 4, masterTotal: 3,
            ownerKnown: true, ownerMatches: true, exemplarsComplete: true));
        Assert.Equal(Api5Session.DerivedSourceDecision.AllSameFile, Api5Session.DecideDerivedSource(
            isInitial: false, sameFile: true, sameFileCount: 3, masterTotal: 3,
            ownerKnown: true, ownerMatches: false, exemplarsComplete: true));
        Assert.Equal(Api5Session.DerivedSourceDecision.InitialObject, Api5Session.DecideDerivedSource(
            isInitial: true, sameFile: true, sameFileCount: 3, masterTotal: 3,
            ownerKnown: true, ownerMatches: false, exemplarsComplete: true));
        Assert.Equal(Api5Session.DerivedSourceDecision.Unverified, Api5Session.DecideDerivedSource(
            isInitial: false, sameFile: true, sameFileCount: 4, masterTotal: 3,
            ownerKnown: false, ownerMatches: false, exemplarsComplete: true));
    }

    private static FilletReadDto Read(bool? variableRadiusOn, int? variableRadiusCount = null) => new(
        2d, null, null, null, 1, null, Array.Empty<string>(), variableRadiusOn, null, variableRadiusCount);

    [Fact]
    public void RadiusEdit_PicksTheOrdinaryFilletBesideAVariableOneOfTheSameRadius()
    {
        var (ordinaryIndex, ordinaryDecision) = Api5Session.DecideRadiusEdit(
        [
            new Api5Session.RadiusEditCandidate(0, Read(variableRadiusOn: false, variableRadiusCount: 0)),
            new Api5Session.RadiusEditCandidate(1, Read(variableRadiusOn: true, variableRadiusCount: 2)),
        ]);
        Assert.Equal(0, ordinaryIndex);
        Assert.Equal(Api5Session.RadiusEditDecision.Selected, ordinaryDecision);

        var (unreadIndex, unreadDecision) = Api5Session.DecideRadiusEdit(
        [
            new Api5Session.RadiusEditCandidate(0, Read(variableRadiusOn: false)),
            new Api5Session.RadiusEditCandidate(1, null),
        ]);
        Assert.Null(unreadIndex);
        Assert.Equal(Api5Session.RadiusEditDecision.UnreadKind, unreadDecision);

        var (variableIndex, variableDecision) = Api5Session.DecideRadiusEdit(
        [
            new Api5Session.RadiusEditCandidate(0, Read(variableRadiusOn: true, variableRadiusCount: 2)),
        ]);
        Assert.Null(variableIndex);
        Assert.Equal(Api5Session.RadiusEditDecision.VariableRadius, variableDecision);

        var (ambiguousIndex, ambiguousDecision) = Api5Session.DecideRadiusEdit(
        [
            new Api5Session.RadiusEditCandidate(0, Read(variableRadiusOn: false)),
            new Api5Session.RadiusEditCandidate(1, Read(variableRadiusOn: false)),
        ]);
        Assert.Null(ambiguousIndex);
        Assert.Equal(Api5Session.RadiusEditDecision.Ambiguous, ambiguousDecision);

        var (noneIndex, noneDecision) = Api5Session.DecideRadiusEdit(Array.Empty<Api5Session.RadiusEditCandidate>());
        Assert.Null(noneIndex);
        Assert.Equal(Api5Session.RadiusEditDecision.None, noneDecision);
    }

    [Fact]
    public void TangentRead_KeepsNotReadApartFromFalse()
    {
        Assert.Null(Api5Session.DerivedSafeNullableBool(
            () => throw new COMException("not read")));
        Assert.False(Api5Session.DerivedSafeNullableBool(() => false));
        Assert.True(Api5Session.DerivedSafeNullableBool(() => true));
    }

    [Fact]
    public void ComFailureRevision_IsBumpedOnlyWhenTheNormalPathDidNotAlreadyMoveIt()
    {
        Assert.True(Api5Session.FailureNeedsRevisionBump(7, 7));
        Assert.False(Api5Session.FailureNeedsRevisionBump(7, 8));
    }

    [Fact]
    public void TransferredEdge_ComparesEndpointsAndLength()
    {
        Assert.True(Api5Session.TransferredEdgeMatches(
            [40, 0, 0], [40, 0, 20], 20, [40, 0, 0], [40, 0, 20], 20, out var same));
        Assert.Contains("сдвиг начала", same, StringComparison.Ordinal);

        Assert.False(Api5Session.TransferredEdgeMatches(
            [40, 0, 0], [40, 0, 20], 20, [0, 30, 0], [0, 30, 20], 20, out var shifted));
        Assert.Contains("сдвиг начала", shifted, StringComparison.Ordinal);

        Assert.False(Api5Session.TransferredEdgeMatches(
            [40, 0, 0], [40, 0, 20], 20, [40, 0, 20], [40, 0, 0], 20, out _));
        Assert.False(Api5Session.TransferredEdgeMatches(
            [40, 0, 0], [40, 0, 20], 20, [40, 0, 0], [40, 0, 19], 19, out _));
    }

    [Fact]
    public void TransferredFace_ComparesPlaneAndArea()
    {
        FacePlacementMatch.PlanarFace source = new(
            [0d, 0d, 0d], [0d, 0d, 1d], 100d);
        Assert.True(Api5Session.TransferredFaceMatches(
            source, 100d, true, [1d, 2d, 0d], [0d, 0d, 1d], 100d, out var same));
        Assert.Contains("площадь", same, StringComparison.Ordinal);

        Assert.False(Api5Session.TransferredFaceMatches(
            source, 100d, true, [1d, 2d, 5d], [0d, 0d, 1d], 100d, out _));
        Assert.False(Api5Session.TransferredFaceMatches(
            source, 100d, true, [1d, 2d, 0d], [0d, 1d, 0d], 100d, out _));
        Assert.False(Api5Session.TransferredFaceMatches(
            source, 100d, true, [1d, 2d, 0d], [0d, 0d, 1d], 200d, out _));
        Assert.False(Api5Session.TransferredFaceMatches(
            source, 100d, false, [1d, 2d, 0d], [0d, 0d, 1d], 100d, out _));
        Assert.False(Api5Session.TransferredFaceMatches(
            source, 100d, true, null, [0d, 0d, 1d], 100d, out _));
    }

    [Fact]
    public void VariableRadiusFailure_FlagsAndNamesTheCreatedPoints()
    {
        Assert.True(Api5Session.VariableRadiusFailurePartial(pointsCreated: true, rollbackPartial: false));
        Assert.True(Api5Session.VariableRadiusFailurePartial(pointsCreated: false, rollbackPartial: true));
        Assert.False(Api5Session.VariableRadiusFailurePartial(pointsCreated: false, rollbackPartial: false));

        var text = Api5Session.PointsStateText(new[] { "point:a", "point:b" });
        Assert.Contains("point:a", text, StringComparison.Ordinal);
        Assert.Contains("point:b", text, StringComparison.Ordinal);
        Assert.Contains("2", text, StringComparison.Ordinal);
        Assert.Equal(string.Empty, Api5Session.PointsStateText(Array.Empty<string>()));
    }

    [Fact]
    public void PipeElement_InputRulesAndThreshold_AreHeldByTests()
    {
        Assert.False(Api5Session.PipeElementAvailable(null));
        Assert.False(Api5Session.PipeElementAvailable("23.0.0.0"));
        Assert.True(Api5Session.PipeElementAvailable("24.0.0.0"));
        Assert.True(Api5Session.PipeElementAvailable("25.0.5.0"));

        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidatePipeElementCommand(new PipeElementCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                PathRef = "sketch:a",
                OuterDiameterMm = 10,
                Operation = PipeElementOperation.NewBody,
            } with { EdgeRefs = ["edge:a"] }));

        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidatePipeElementCommand(new PipeElementCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                OuterDiameterMm = 10,
                Operation = PipeElementOperation.NewBody,
            }));

        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidatePipeElementCommand(new PipeElementCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                PathRef = "sketch:a",
                OuterDiameterMm = 0,
                Operation = PipeElementOperation.NewBody,
            }));

        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidatePipeElementCommand(new PipeElementCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                PathRef = "sketch:a",
                OuterDiameterMm = 10,
                InnerDiameterMm = 10,
                Operation = PipeElementOperation.NewBody,
            }));

        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidatePipeElementCommand(new PipeElementCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                EdgeRefs = ["edge:a"],
                OuterDiameterMm = 10,
                Operation = PipeElementOperation.Cut,
            }));

        Api5Session.ValidatePipeElementCommand(new PipeElementCommand
        {
            DocumentId = "doc",
            ExpectedRevision = 1,
            PathRef = "sketch:a",
            OuterDiameterMm = 10,
            InnerDiameterMm = 6,
            Operation = PipeElementOperation.Cut,
        });
    }

    [Fact]
    public void PipeElement_VolumeIsAnnulusAreaTimesLength()
    {
        var area = Api5Session.PipeElementArea(10, 6);
        Assert.Equal(Math.PI * 16, area, 9);
        Assert.Equal(Math.PI * 16 * 25, Api5Session.PipeElementExpectedVolume(10, 6, 25), 9);
        Assert.Equal(Math.PI * 25 * 100, Api5Session.PipeElementExpectedVolume(10, 0, 100), 9);
        Assert.Equal("two_diameters", Api5Session.PipeBuildingTypeName(0));
        Assert.Equal("wall_thickness", Api5Session.PipeBuildingTypeName(1));
        Assert.Equal("not_read", Api5Session.PipeBuildingTypeName(null));
        Assert.Equal("new_body", Api5Session.PipeOperationResultName(1));
        Assert.Equal("cut", Api5Session.PipeOperationResultName(2));
    }

    [Fact]
    public void PipeVolume_UsesChainToleranceOnlyForItsOwnCalculation()
    {
        const double expected = 1000;
        const double measured = 1003;
        var ownChain = Api5Session.EvaluatePipeVolume(
            expected, measured, ownCalculation: true, edgeCount: 3);
        Assert.Equal(DeclaredExpectationVerdict.Confirmed, ownChain.Verdict);
        Assert.Equal(5d, ownChain.ToleranceMm3);
        Assert.True(ownChain.IsConfirmed);

        var ownEdge = Api5Session.EvaluatePipeVolume(
            expected, measured, ownCalculation: true, edgeCount: 1);
        Assert.Equal(DeclaredExpectationVerdict.NotConfirmed, ownEdge.Verdict);

        var declaredChain = Api5Session.EvaluatePipeVolume(
            expected, measured, ownCalculation: false, edgeCount: 3);
        Assert.Equal(DeclaredExpectationVerdict.NotConfirmed, declaredChain.Verdict);
        Assert.Equal(DeclaredExpectation.Tolerance(expected), declaredChain.ToleranceMm3);

        var unreadEdges = Api5Session.EvaluatePipeVolume(
            expected, measured, ownCalculation: true, edgeCount: null);
        Assert.Equal(DeclaredExpectationVerdict.Unverifiable, unreadEdges.Verdict);
        Assert.Contains("pipe_trajectory_edges_not_read", unreadEdges.Reason, StringComparison.Ordinal);

        var exact = Api5Session.EvaluatePipeVolume(
            expected, measuredMm3: 1000.0001, ownCalculation: true, edgeCount: null);
        Assert.Equal(DeclaredExpectationVerdict.Confirmed, exact.Verdict);

        var unread = Api5Session.EvaluatePipeVolume(
            expected, measuredMm3: null, ownCalculation: true, edgeCount: 1);
        Assert.Equal(DeclaredExpectationVerdict.Unverifiable, unread.Verdict);
    }

    [Fact]
    public void PipeVolumeLevel_LowersOnMismatchAndOnGap()
    {
        var confirmed = Api5Session.EvaluatePipeVolume(
            1000, 1003, ownCalculation: true, edgeCount: 3);
        var mismatched = Api5Session.EvaluatePipeVolume(
            1000, 1003, ownCalculation: true, edgeCount: 1);
        var unverifiable = Api5Session.EvaluatePipeVolume(
            1000, 1003, ownCalculation: true, edgeCount: null);

        Assert.Equal(VerificationLevel.GeometryChecked,
            Api5Session.PipeVolumeLevel(VerificationLevel.GeometryChecked, confirmed));
        Assert.Equal(VerificationLevel.StructureChecked,
            Api5Session.PipeVolumeLevel(VerificationLevel.GeometryChecked, mismatched));
        Assert.Equal(VerificationLevel.StructureChecked,
            Api5Session.PipeVolumeLevel(VerificationLevel.GeometryChecked, unverifiable));
        Assert.Equal(VerificationLevel.CallReturned,
            Api5Session.PipeVolumeLevel(VerificationLevel.CallReturned, mismatched));
    }

    [Fact]
    public void PipeRevisionOutcome_NamesThreeOutcomes()
    {
        Assert.Equal("поднята здесь", Api5Session.PipeRevisionOutcomeText(true, false));
        Assert.Equal("поднята раньше", Api5Session.PipeRevisionOutcomeText(false, true));
        Assert.Equal("не поднималась", Api5Session.PipeRevisionOutcomeText(false, false));
    }

    [Fact]
    public void PipeDiameterGrowth_IsRefusedWhenTrajectoryStraightnessIsUnconfirmed()
    {
        var unconfirmed = new Api5Session.PipeExistingTrajectory(
            1, Array.Empty<double>(), RadiiUnread: false, StraightUnconfirmed: true, Note: null);
        var refusal = Assert.Throws<KompasContractException>(() =>
            Api5Session.EnsurePipeDiameterFitsTrajectory(12, unconfirmed));
        Assert.Equal(ErrorCodes.CapabilityUnavailable, refusal.Code);
        Assert.Contains("Прямизна", refusal.Message, StringComparison.Ordinal);

        var straight = new Api5Session.PipeExistingTrajectory(
            1, Array.Empty<double>(), RadiiUnread: false, StraightUnconfirmed: false, Note: null);
        Api5Session.EnsurePipeDiameterFitsTrajectory(12, straight);
    }

    [Fact]
    public void PipeTrajectoryEdit_IsRefusedWithAdviceToRecreate()
    {
        var refusal = Api5Session.PipeTrajectoryEditRefusal();
        Assert.Equal(ErrorCodes.CapabilityUnavailable, refusal.Code);
        Assert.Contains("Траектория", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Удалите", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("создайте заново", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("v24", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("v25", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PipeDescription_ExplainsUseAndLimits()
    {
        var pipe = ToolCatalog.All.Single(tool => tool.Name == "kompas_pipe_element").Description;
        Assert.Contains("Когда брать", pipe, StringComparison.Ordinal);
        Assert.Contains("kompas_sweep", pipe, StringComparison.Ordinal);
        Assert.Contains("path_ref", pipe, StringComparison.Ordinal);
        Assert.Contains("edge_refs", pipe, StringComparison.Ordinal);
        Assert.Contains("outer_diameter_mm", pipe, StringComparison.Ordinal);
        Assert.Contains("inner_diameter_mm", pipe, StringComparison.Ordinal);
        Assert.Contains("new_body", pipe, StringComparison.Ordinal);
        Assert.Contains("cut", pipe, StringComparison.Ordinal);
        Assert.Contains("union", pipe, StringComparison.Ordinal);
        Assert.Contains("толщину стенки", pipe, StringComparison.Ordinal);
        Assert.Contains("kompas_delete_feature", pipe, StringComparison.Ordinal);
        Assert.Contains("ЦЕПОЧКА ИЗ НЕСКОЛЬКИХ РЁБЕР", pipe, StringComparison.Ordinal);
        Assert.Contains("v24", pipe, StringComparison.Ordinal);
        Assert.Contains("v25", pipe, StringComparison.Ordinal);
        Assert.Contains("может остаться без траектории", pipe, StringComparison.Ordinal);
        Assert.Contains("исход нестабилен", pipe, StringComparison.Ordinal);
        Assert.Contains("стержень", pipe, StringComparison.Ordinal);
        Assert.Contains("обычного отверстия", pipe, StringComparison.Ordinal);
        Assert.Contains("число кусков не заявляется", pipe, StringComparison.Ordinal);
    }

    [Fact]
    public void Retry_OnlyForTheMeasuredFilletRefusals()
    {
        Assert.True(Api5Session.IsRetryableFullFillet(Refusal("feature_error"), out _));
        Assert.True(Api5Session.IsRetryableFullFillet(Refusal("full_fillet_on_other_face"), out _));
        Assert.False(Api5Session.IsRetryableFullFillet(Refusal("full_fillet_not_applied"), out _));
        Assert.False(Api5Session.IsRetryableFullFillet(Refusal("feature_error", snapshot: false), out _));
        Assert.False(Api5Session.IsRetryableFullFillet(
            new KompasContractException(ErrorCodes.InvalidArgument, "x"), out _));
        Assert.True(Api5Session.IsRetryableVariableRadius(Refusal("fillet_on_other_edge"), out _));
        Assert.False(Api5Session.IsRetryableVariableRadius(
            Refusal("variable_radius_not_built"), out _));
    }

    [Fact]
    public void Retry_SecondFailureKeepsTheCodeAndNamesBothAttempts()
    {
        var second = new KompasContractException(ErrorCodes.GeometryFailed, "вторая",
            RetryPolicy.ReacquireContext, partialEffects: true, details: SnapshotOf("feature_error"));
        var combined = Api5Session.WithSecondAttemptFailure(second, "full_fillet_on_other_face",
            "первая попытка");

        Assert.Equal(ErrorCodes.GeometryFailed, combined.Code);
        Assert.Equal("feature_error", combined.Details!["code"]);
        Assert.Equal(2, combined.Details!["attempts"]);
        var first = (Dictionary<string, object?>)combined.Details["first_attempt"]!;
        Assert.Equal("full_fillet_on_other_face", first["code"]);
        Assert.Contains("Попыток было две", combined.Message, StringComparison.Ordinal);
        var snapshot = (Dictionary<string, object?>)combined.Details["failure_snapshot"]!;
        Assert.Equal(2, snapshot["attempts"]);
    }

    [Fact]
    public void Retry_PlanesSnapshotRoundTripsPointNormalArea()
    {
        var snapshot = new Dictionary<string, object?>
        {
            ["planes"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "side1",
                    ["plane_point_mm"] = new[] { 0d, 0d, 10d },
                    ["plane_normal"] = new[] { 0d, 0d, 1d },
                    ["area_mm2"] = 1000d,
                },
            },
        };

        var planes = Api5Session.SnapshotPlanes(snapshot);
        Assert.NotNull(planes);
        var plane = Assert.Single(planes!);
        Assert.Equal("side1", plane.Role);
        Assert.Equal(new[] { 0d, 0d, 10d }, plane.Point);
        Assert.Equal(new[] { 0d, 0d, 1d }, plane.Normal);
        Assert.Equal(1000d, plane.Area);
        Assert.Null(Api5Session.SnapshotPlanes(new Dictionary<string, object?>()));
    }

    [Fact]
    public void Retry_TreeDiffRemovesOneOccurrenceOnly()
    {
        Assert.Equal(new[] { "a", "c" }, Api5Session.RemoveOne(new List<string> { "a", "b", "c" }, "b"));
        Assert.Null(Api5Session.RemoveOne(new List<string> { "a" }, "b"));
    }

    [Fact]
    public void Descriptions_ExplainWhenToUseAndHowToAddressFaces()
    {
        var full = ToolCatalog.All.Single(tool => tool.Name == "kompas_full_fillet").Description;
        Assert.Contains("Когда брать", full, StringComparison.Ordinal);
        Assert.Contains("обычное скругление", full, StringComparison.Ordinal);
        Assert.Contains("центральную грань", full, StringComparison.Ordinal);
        Assert.Contains("side1_face_refs", full, StringComparison.Ordinal);
        Assert.Contains("side2_face_refs", full, StringComparison.Ordinal);
        Assert.Contains("center_face_refs", full, StringComparison.Ordinal);
        Assert.Contains("наборы", full, StringComparison.Ordinal);
        Assert.Contains("Tangent", full, StringComparison.Ordinal);
        Assert.Contains("kompas_update_feature", full, StringComparison.Ordinal);
        Assert.Contains("full_fillet", full, StringComparison.Ordinal);

        var variable = ToolCatalog.All.Single(tool => tool.Name == "kompas_fillet").Description;
        Assert.Contains("ПЕРЕМЕННЫЙ РАДИУС", variable, StringComparison.Ordinal);
        Assert.Contains("variable_radius", variable, StringComparison.Ordinal);
        Assert.Contains("0%", variable, StringComparison.Ordinal);
        Assert.Contains("100%", variable, StringComparison.Ordinal);
        Assert.Contains("прямом ребре", variable, StringComparison.Ordinal);
        Assert.Contains("крайние точки", variable, StringComparison.Ordinal);
        Assert.Contains("radius_mm", variable, StringComparison.Ordinal);
        Assert.Contains("Points3D", variable, StringComparison.Ordinal);
        Assert.Contains("unverified_aspects", variable, StringComparison.Ordinal);
    }

    private static Dictionary<string, object?> SnapshotOf(string code, bool withSnapshot = true) => new()
    {
        ["code"] = code,
        ["failure_snapshot"] = withSnapshot
            ? new Dictionary<string, object?> { ["code"] = code }
            : null,
    };

    private static KompasContractException Refusal(string code, bool snapshot = true) =>
        new(ErrorCodes.GeometryFailed, "отказ", RetryPolicy.ReacquireContext,
            details: SnapshotOf(code, snapshot));
}
