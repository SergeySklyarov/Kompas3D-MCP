using System.Runtime.InteropServices;
using KompasMcp.Api5Adapter;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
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
}
