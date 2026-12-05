using KompasMcp.Domain.References;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The component-address rule — as a table, without KOMPAS.</summary>
/// <remarks>TEST: the pure function is checked against the measured fixture shape: two different files of one
/// name and an instance excluded from the calculation sitting BEFORE them. That excluded instance is in
/// <c>ksPartCollection</c> and absent from <c>IPart7.PartsEx</c>, so a counter over the records shifts every
/// later address by one — the defect this rule exists to remove.
/// History: docs/decisions/tests.md#component-identity</remarks>
public class ComponentAddressTests
{
    private const string DirA = @"C:\fixture\a";
    private const string DirB = @"C:\fixture\b";

    /// <summary>A 4×4 rigid transform translated by <paramref name="x"/> millimetres.</summary>
    private static double[] At(double x) =>
    [
        1, 0, 0, 0,
        0, 1, 0, 0,
        0, 0, 1, 0,
        x, 0, 0, 1,
    ];

    private static ComponentInstance Instance(string? path, double? x, bool? excluded = false) =>
        new(path, x is null ? null : At(x.Value), excluded);

    /// <summary>The measured collection: a#1, a#2 (hidden), a#3 (EXCLUDED), b#1, sub#1, sub#2.</summary>
    private static List<ComponentInstance> FixtureCollection() =>
    [
        Instance(Path.Combine(DirA, "part.m3d"), 0),
        Instance(Path.Combine(DirA, "part.m3d"), 100),
        Instance(Path.Combine(DirA, "part.m3d"), 150, excluded: true),
        Instance(Path.Combine(DirB, "part.m3d"), 200),
        Instance(@"C:\fixture\sub.m3d", 300),
        Instance(@"C:\fixture\sub.m3d", 400),
    ];

    [Fact]
    public void ExcludedInstanceBeforeTheOthers_DoesNotShiftTheAddress()
    {
        // INVARIANT: the address is the index in the flat collection. Record #3 (b/part.m3d) must land on
        // index 3, not on 2 — index 2 holds the EXCLUDED a/part.m3d, which is exactly the foreign component a
        // counter would address.
        var collection = FixtureCollection();

        var b = ComponentAddress.Locate(Instance(Path.Combine(DirB, "part.m3d"), 200), collection);
        var subFirst = ComponentAddress.Locate(Instance(@"C:\fixture\sub.m3d", 300), collection);
        var subSecond = ComponentAddress.Locate(Instance(@"C:\fixture\sub.m3d", 400), collection);

        Assert.Equal(3, b.Index);
        Assert.Equal(4, subFirst.Index);
        Assert.Equal(5, subSecond.Index);
    }

    [Fact]
    public void SameFileNameInAnotherFolder_IsADifferentComponent()
    {
        // INVARIANT: two files of one name are exactly the pair a name comparison confirms as "the same".
        // The first a/part.m3d record must resolve to index 0 and never to index 3.
        var verdict = ComponentAddress.Locate(
            Instance(Path.Combine(DirA, "part.m3d"), 0), FixtureCollection());

        Assert.Equal(0, verdict.Index);
    }

    [Fact]
    public void SeveralInstancesOfOneFile_AreToldApartByPlacement()
    {
        // Both a/part.m3d records share a path, so only the placement distinguishes them.
        var collection = FixtureCollection();

        Assert.Equal(0, ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 0), collection).Index);
        Assert.Equal(1, ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 100), collection).Index);
    }

    [Fact]
    public void InstancesAtOnePlacement_AreToldApartByTheirRelativeOrder()
    {
        // MEASURED last resort: with equal placements no documented property tells the instances of one file
        // apart, so the k-th record of that file takes the k-th instance of that file. "No address" here would
        // refuse every assembly of identical parts.
        List<ComponentInstance> collection =
        [
            Instance(Path.Combine(DirA, "part.m3d"), 0),
            Instance(Path.Combine(DirA, "part.m3d"), 0),
            Instance(Path.Combine(DirB, "part.m3d"), 200),
        ];

        var first = ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 0), collection, 0);
        var second = ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 0), collection, 1);
        var beyond = ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 0), collection, 2);

        Assert.Equal(0, first.Index);
        Assert.Equal(1, second.Index);
        Assert.Null(beyond.Index);
        Assert.Contains("относительный порядок", first.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoInstancesOfOneFileAtOnePlacement_GetDistinctAddressesInTheRecordOrder()
    {
        // INVARIANT: such a pair is NOT refused. Both instances are interchangeable, so refusing would take
        // away the client's ability to delete one of them; the k-th record of the file resolves to the k-th
        // instance of that file, which is the order the enumeration itself emits.
        List<ComponentInstance> collection =
        [
            Instance(Path.Combine(DirA, "part.m3d"), 0),
            Instance(Path.Combine(DirA, "part.m3d"), 0),
            Instance(Path.Combine(DirB, "part.m3d"), 200),
        ];

        var addresses = Enumerable.Range(0, 2)
            .Select(rank => ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 0), collection, rank))
            .ToList();

        Assert.All(addresses, verdict => Assert.NotNull(verdict.Index));
        Assert.Equal(new[] { 0, 1 }, addresses.Select(verdict => verdict.Index!.Value));
        // Both elements are the same file at the same placement — that is exactly why no documented property
        // tells them apart, and why the address still resolves each record to its own element.
        var resolved = addresses.Select(verdict => collection[verdict.Index!.Value]).ToList();
        Assert.All(resolved, element => Assert.True(ComponentAddress.SameSource(
            Path.Combine(DirA, "part.m3d"), element.SourcePath)));
        Assert.True(ComponentAddress.SameMatrix(resolved[0].Matrix, resolved[1].Matrix));
    }

    [Fact]
    public void InsertedInstance_IsTheLastRecordOfItsFile()
    {
        // INVARIANT: the insert appends, so the new instance is the LAST record of its file. The rank must
        // follow it: with rank 0 a second instance at the same placement resolves to the FIRST one, and every
        // later mutation lands on that neighbour instead of the new component.
        List<ComponentInstance> collection =
        [
            Instance(Path.Combine(DirA, "part.m3d"), 0),
            Instance(Path.Combine(DirA, "part.m3d"), 0),
            Instance(Path.Combine(DirB, "part.m3d"), 200),
        ];

        var rank = ComponentAddress.LastRank(collection, Path.Combine(DirA, "part.m3d"));
        var verdict = ComponentAddress.Locate(Instance(Path.Combine(DirA, "part.m3d"), 0), collection, rank);

        Assert.Equal(1, rank);
        Assert.Equal(1, verdict.Index);
    }

    [Fact]
    public void LastRank_SkipsExcludedInstancesAndAnUnknownSource()
    {
        // An excluded instance is not a record of PartsEx, so it never consumes a rank — the same rule the
        // address search itself follows. An unread source has no rank to compute and stays at the first one.
        var collection = FixtureCollection();

        Assert.Equal(1, ComponentAddress.LastRank(collection, Path.Combine(DirA, "part.m3d")));
        Assert.Equal(0, ComponentAddress.LastRank(collection, Path.Combine(DirB, "part.m3d")));
        Assert.Equal(0, ComponentAddress.LastRank(collection, null));
    }

    [Fact]
    public void ExcludedInstance_IsNeverTheTargetOfARecord()    {
        // INVARIANT: an excluded instance is exactly the one PartsEx omits, so it is not a candidate even
        // when its path is the only one that matches.
        List<ComponentInstance> collection =
        [
            Instance(Path.Combine(DirB, "part.m3d"), 200, excluded: true),
        ];

        var verdict = ComponentAddress.Locate(Instance(Path.Combine(DirB, "part.m3d"), 200), collection);

        Assert.Null(verdict.Index);
        Assert.Contains("неисключённого", verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void UniqueSource_WithAnotherPlacement_IsNotConfirmed()
    {
        // The path is unique in the collection, yet the placement differs: the two sides describe different
        // instances, so the address is refused rather than taken from the path alone.
        var verdict = ComponentAddress.Locate(
            Instance(Path.Combine(DirB, "part.m3d"), 999), FixtureCollection());

        Assert.Null(verdict.Index);
        Assert.Contains("ДРУГОМУ размещению", verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void UniqueSource_WithoutAPlacement_IsConfirmedByThePath()
    {
        // "Placement not read" is not a mismatch: with a single instance of that file the path decides.
        var verdict = ComponentAddress.Locate(
            new ComponentInstance(Path.Combine(DirB, "part.m3d"), null, Excluded: false), FixtureCollection());

        Assert.Equal(3, verdict.Index);
        Assert.Contains("размещение не сверено", verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownSource_GetsNoAddress()
    {
        var verdict = ComponentAddress.Locate(Instance(@"C:\fixture\c\part.m3d", 0), FixtureCollection());

        Assert.Null(verdict.Index);
        Assert.Contains("неисключённого экземпляра", verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void UnreadSource_GetsNoAddress()
    {
        // "Not read" is not "matched": nothing to compare means no address.
        var verdict = ComponentAddress.Locate(Instance(null, 0), FixtureCollection());

        Assert.Null(verdict.Index);
        Assert.Contains("не прочитан", verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void SameSource_ComparesTheFullPathCaseInsensitively()
    {
        Assert.True(ComponentAddress.SameSource(@"C:\A\part.m3d", @"c:\a\PART.M3D"));
        Assert.False(ComponentAddress.SameSource(@"C:\a\part.m3d", @"C:\b\part.m3d"));
        Assert.False(ComponentAddress.SameSource(@"C:\a\part.m3d", "part.m3d"));
        Assert.False(ComponentAddress.SameSource(null, @"C:\a\part.m3d"));
        Assert.False(ComponentAddress.SameSource("   ", @"C:\a\part.m3d"));
    }

    [Fact]
    public void SameMatrix_UsesTheProjectTolerance()
    {
        Assert.True(ComponentAddress.SameMatrix(At(0), At(0.005)));
        Assert.False(ComponentAddress.SameMatrix(At(0), At(0.5)));
        Assert.False(ComponentAddress.SameMatrix(At(0), null));
        Assert.False(ComponentAddress.SameMatrix(null, null));
        Assert.False(ComponentAddress.SameMatrix(At(0), [1, 0, 0]));
    }
}
