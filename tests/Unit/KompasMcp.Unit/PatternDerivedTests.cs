using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Expected placements, refusals and description of the derived component array (SM-22).</summary>
/// <remarks>MEASURED: the copies repeat the master's relative transforms and the source stays.
/// History: docs/decisions/part-ops.md#derived-implemented</remarks>
public class PatternDerivedTests
{
    private static double[] Pose(double x, double y, double angleDeg)
    {
        var radians = angleDeg * Math.PI / 180d;
        var c = Math.Cos(radians);
        var s = Math.Sin(radians);
        return
        [
            c, s, 0, 0,
            -s, c, 0, 0,
            0, 0, 1, 0,
            x, y, 0, 1,
        ];
    }

    [Fact]
    public void GridMaster_CopiesAnotherComponentAtRelativeOffsets()
    {
        var master = new[] { Pose(0, 0, 0), Pose(20, 0, 0), Pose(40, 0, 0) };
        var (copies, gap) = DerivedPatternProof.Copies([Pose(5, 30, 0)], Pose(0, 0, 0), master, 3);

        Assert.Null(gap);
        Assert.Equal(2, copies.Count);
        Assert.True(DerivedPatternProof.PoseNear(copies[0], Pose(25, 30, 0)));
        Assert.True(DerivedPatternProof.PoseNear(copies[1], Pose(45, 30, 0)));
    }

    [Fact]
    public void CircularMaster_RotatesCopiesLikeMasterExemplars()
    {
        var master = new[]
        {
            Pose(20, 0, 0),
            Pose(20 * Math.Cos(Math.PI / 4), 20 * Math.Sin(Math.PI / 4), 45),
            Pose(0, 20, 90),
        };
        var (copies, gap) = DerivedPatternProof.Copies([Pose(5, 30, 0)], Pose(20, 0, 0), master, 3);

        Assert.Null(gap);
        Assert.Equal(2, copies.Count);
        Assert.True(DerivedPatternProof.PoseNear(copies[0], Pose(-17.6777, 24.7487, 45)));
        Assert.True(DerivedPatternProof.PoseNear(copies[1], Pose(-30, 5, 90)));
    }

    [Fact]
    public void MultipleSources_EachGetsEveryNonBaseCopy()
    {
        var master = new[] { Pose(0, 0, 0), Pose(20, 0, 0), Pose(40, 0, 0) };
        var sources = new[] { Pose(5, 30, 0), Pose(60, 60, 0) };
        var (copies, gap) = DerivedPatternProof.Copies(sources, Pose(0, 0, 0), master, 3);

        Assert.Null(gap);
        Assert.Equal(4, copies.Count);
        Assert.Contains(copies, copy => DerivedPatternProof.PoseNear(copy, Pose(25, 30, 0)));
        Assert.Contains(copies, copy => DerivedPatternProof.PoseNear(copy, Pose(45, 30, 0)));
        Assert.Contains(copies, copy => DerivedPatternProof.PoseNear(copy, Pose(80, 60, 0)));
        Assert.Contains(copies, copy => DerivedPatternProof.PoseNear(copy, Pose(100, 60, 0)));
    }

    [Fact]
    public void MasterCountMismatch_NamesTheGap()
    {
        var master = new[] { Pose(0, 0, 0), Pose(20, 0, 0) };
        var (copies, gap) = DerivedPatternProof.Copies([Pose(5, 30, 0)], Pose(0, 0, 0), master, 3);

        Assert.Empty(copies);
        Assert.Contains("2", gap, StringComparison.Ordinal);
        Assert.Contains("3", gap, StringComparison.Ordinal);
    }

    [Fact]
    public void MatchPoses_DetectsARotatedCopyAtTheSameOrigin()
    {
        var (matched, _) = DerivedPatternProof.MatchPoses(
            [Pose(0, 0, 90)], [Pose(0, 0, 0)]);

        Assert.False(matched);
    }

    [Fact]
    public void Coincidences_AreCountedByPosition()
    {
        var copies = new[]
        {
            DerivedPatternProof.Origin(Pose(0, 0, 0)),
            DerivedPatternProof.Origin(Pose(20, 0, 0)),
            DerivedPatternProof.Origin(Pose(5, 5, 0)),
        };
        var standing = new[]
        {
            DerivedPatternProof.Origin(Pose(0, 0, 0)),
            DerivedPatternProof.Origin(Pose(20, 0, 0)),
        };

        Assert.Equal(2, DerivedPatternProof.CountCoincidences(copies, standing));
    }

    [Fact]
    public void Validation_RefusesEmptyAndDuplicateSources()
    {
        var empty = Assert.Throws<KompasContractException>(() => Api5Session.ValidatePatternDerived(
            new PatternDerivedCommand
            {
                DocumentId = "doc",
                SourceRefs = [],
                MasterPatternRef = "feature:master",
                ExpectedRevision = 1,
            }));
        Assert.Equal(ErrorCodes.InvalidArgument, empty.Code);

        var duplicate = Assert.Throws<KompasContractException>(() => Api5Session.ValidatePatternDerived(
            new PatternDerivedCommand
            {
                DocumentId = "doc",
                SourceRefs = ["component:a", "component:a"],
                MasterPatternRef = "feature:master",
                ExpectedRevision = 1,
            }));
        Assert.Equal(ErrorCodes.InvalidArgument, duplicate.Code);
        Assert.Contains("повтор", duplicate.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_AllowsDistinctSourcesAndMaster()
    {
        Api5Session.ValidatePatternDerived(new PatternDerivedCommand
        {
            DocumentId = "doc",
            SourceRefs = ["component:a", "component:b"],
            MasterPatternRef = "feature:master",
            ExpectedRevision = 1,
            OrientBySample = true,
        });
    }

    [Fact]
    public void Description_ExplainsPlacementAssociativityAndDifferenceFromGrid()
    {
        var description = ToolCatalog.All.Single(t => t.Name == "kompas_pattern_derived").Description;

        Assert.Contains("Второй компонент", description, StringComparison.Ordinal);
        Assert.Contains("следует за ним", description, StringComparison.Ordinal);
        Assert.Contains("исходный компонент остаётся", description, StringComparison.Ordinal);
        Assert.Contains("orient_by_sample", description, StringComparison.Ordinal);
        Assert.Contains("SampleExemplar", description, StringComparison.Ordinal);
        Assert.Contains("AllowNesting", description, StringComparison.Ordinal);
        Assert.Contains("AllowDeleted", description, StringComparison.Ordinal);
        Assert.Contains("сетка", description, StringComparison.Ordinal);
        Assert.Contains("кривой", description, StringComparison.Ordinal);
        Assert.Contains("kompas_update_feature", description, StringComparison.Ordinal);
        Assert.Contains("kompas_pattern_grid", description, StringComparison.Ordinal);
    }
}
