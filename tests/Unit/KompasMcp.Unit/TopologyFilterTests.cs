using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>What a narrowing topology query keeps, and what it REFUSES to keep silently.</summary>
/// <remarks>The rule is a pure function of the request, so every branch is exercised without a CAD session.
/// The numbers are the ones the self-build body answers: an edge of ~20 mm, a circle of R19.05 on a pad.
/// History: docs/decisions/adapter-core.md#topology-filter</remarks>
public class TopologyFilterTests
{
    private static ReadTopologyCommand Command(
        string include = "edges",
        string? detail = null,
        IReadOnlyList<string>? curveTypes = null,
        IReadOnlyList<string>? surfaceTypes = null,
        BoundingBoxDto? region = null,
        IReadOnlyList<double>? radius = null,
        int? limit = null) => new()
    {
        DocumentId = "00000000000000000000000000000000",
        BodyRef = "body:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
        Include = include,
        Detail = detail,
        CurveTypes = curveTypes,
        SurfaceTypes = surfaceTypes,
        RegionMm = region,
        RadiusRangeMm = radius,
        Limit = limit,
    };

    private static string CodeOf(Action action) =>
        Assert.Throws<KompasContractException>(action).Code;

    [Fact]
    public void NoFilter_KeepsEverythingAndClaimsNoNarrowing()
    {
        var filter = TopologyFilter.From(Command());

        Assert.False(filter.Narrows);
        Assert.False(filter.Brief);
        Assert.True(filter.KeepsCurveType("line"));
        Assert.True(filter.KeepsSurfaceType("torus"));
        Assert.True(filter.KeepsRadius(null));
        Assert.True(filter.KeepsRegion(null));
    }

    [Fact]
    public void CurveKinds_KeepTheNamedOnesOnly_AndAnUnknownOneIsRefused()
    {
        var filter = TopologyFilter.From(Command(curveTypes: new[] { "circle", "arc" }));

        Assert.True(filter.Narrows);
        Assert.True(filter.KeepsCurveType("circle"));
        Assert.True(filter.KeepsCurveType("arc"));
        Assert.False(filter.KeepsCurveType("line"));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(curveTypes: new[] { "spline" }))));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(curveTypes: Array.Empty<string>()))));
    }

    [Fact]
    public void KindOfElementThatWasNotAskedFor_IsRefusedRatherThanIgnored()
    {
        // A filter for one kind of element applied to a read of the other kind would either do nothing
        // or do the wrong thing; both are refusals, not a quiet success.
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => TopologyFilter.From(Command(include: "faces", curveTypes: new[] { "line" }))));
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => TopologyFilter.From(Command(include: "edges", surfaceTypes: new[] { "plane" }))));
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => TopologyFilter.From(Command(include: "both",
                region: new BoundingBoxDto(new double[] { 0, 0, 0 }, new double[] { 1, 1, 1 })))));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(include: "range"))));
    }

    [Fact]
    public void Region_KeepsAnEdgeOnlyWhenBothEndsAreInside()
    {
        var filter = TopologyFilter.From(Command(
            region: new BoundingBoxDto(new double[] { -10, -20, 40 }, new double[] { 10, 20, 50 })));

        Assert.True(filter.Narrows);
        Assert.True(filter.KeepsRegion(new[] { new[] { -9.0, 16.0, 46.99 }, new[] { 9.0, 16.0, 46.99 } }));
        // One end outside is the whole answer: the edge is not inside the box.
        Assert.False(filter.KeepsRegion(new[] { new[] { -9.0, 16.0, 46.99 }, new[] { 12.0, 16.0, 46.99 } }));
        // An edge whose ends were not read cannot be proven inside, so it is left out.
        Assert.False(filter.KeepsRegion(null));
        Assert.False(filter.KeepsRegion(Array.Empty<IReadOnlyList<double>>()));
    }

    [Fact]
    public void Region_WithASwappedOrShortBox_IsRefused()
    {
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(
            region: new BoundingBoxDto(new double[] { 10, 0, 0 }, new double[] { 0, 1, 1 })))));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(
            region: new BoundingBoxDto(new double[] { 0, 0 }, new double[] { 1, 1, 1 })))));
    }

    [Fact]
    public void Radius_KeepsTheRange_AndAnUnreadRadiusNeverPassesIt()
    {
        var filter = TopologyFilter.From(Command(radius: new[] { 19.0, 19.1 }));

        Assert.True(filter.Narrows);
        Assert.True(filter.KeepsRadius(19.05));
        Assert.False(filter.KeepsRadius(2.38));
        Assert.False(filter.KeepsRadius(null));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(radius: new[] { 20.0, 19.0 }))));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(radius: new[] { -1.0, 1.0 }))));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(radius: new[] { 1.0 }))));
    }

    [Fact]
    public void Detail_IsFullByDefaultAndRefusesAnUnnamedWord()
    {
        Assert.False(TopologyFilter.From(Command()).Brief);
        Assert.False(TopologyFilter.From(Command(detail: "full")).Brief);
        Assert.True(TopologyFilter.From(Command(detail: "brief")).Brief);
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(detail: "short"))));
    }

    [Fact]
    public void Limit_MustBePositive()
    {
        Assert.Equal(5, TopologyFilter.From(Command(limit: 5)).Limit);
        Assert.True(TopologyFilter.From(Command(limit: 5)).Narrows);
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => TopologyFilter.From(Command(limit: 0))));
    }
}
