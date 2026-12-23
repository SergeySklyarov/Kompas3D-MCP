using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Does the surface an edge operation produced really adjoin the edge it was ASKED for?</summary>
/// <remarks>WHY. A fillet addressed by an edge reference was measured on a DIFFERENT corner after the
/// control rebuild, with the volume moved by the same amount in the opposite direction — so on a body whose
/// corners are equivalent the volume cannot tell "built where asked" from "built elsewhere".
/// NUMBERS. Every coordinate below is the measured one: the Г-plate 100×80 minus 40×30 has a convex corner
/// at (50,−40) and a reflex one at (10,10); an R3 fillet puts the cylinder axis at (47,−37) and (13,13),
/// and a 2×2 chamfer cuts the adjacent faces 2 mm from the edge.
/// History: docs/decisions/adapter-features.md#fillet-on-other-edge</remarks>
public class EdgeSurfaceMatchTests
{
    private static readonly double[] EdgeStart = { 50d, -40d, 0d };
    private static readonly double[] EdgeEnd = { 50d, -40d, 10d };

    // The two planes that meet at the requested edge: the face x = 50 and the face y = −40.
    private static readonly double[][] Planes =
    {
        new[] { 50d, 0d, 0d },
        new[] { 0d, -40d, 0d },
    };

    private static readonly double[][] Normals =
    {
        new[] { 1d, 0d, 0d },
        new[] { 0d, 1d, 0d },
    };

    [Fact]
    public void FilletOnTheRequestedConvexCorner_Adjoins()
    {
        var result = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeEnd,
            axisPoint: new[] { 47d, -37d, -12d },   // measured: the placement origin sits off the body
            axisDirection: new[] { 0d, 0d, 1d },
            radiusMm: 3d,
            Planes, Normals);

        Assert.True(result.Adjoins);
        Assert.Null(result.Code);
    }

    [Fact]
    public void FilletOnTheRequestedReflexCorner_Adjoins()
    {
        // The same rule answers for a reflex corner: the axis is still one radius from both faces, only on
        // the other side of them. Nothing in the rule assumes the corner is convex.
        var result = EdgeSurfaceMatch.FilletAgainstEdge(
            new double[] { 10d, 10d, 0d }, new double[] { 10d, 10d, 10d },
            axisPoint: new[] { 13d, 13d, 0d },
            axisDirection: new[] { 0d, 0d, 1d },
            radiusMm: 3d,
            new[] { new[] { 10d, 0d, 0d }, new[] { 0d, 10d, 0d } },
            new[] { new[] { 1d, 0d, 0d }, new[] { 0d, 1d, 0d } });

        Assert.True(result.Adjoins);
    }

    [Fact]
    public void FilletMovedToAnotherCorner_IsRefused()
    {
        // The measured shape of the defect: the SAME radius, on the reflex corner instead of the convex
        // one that was asked for. The volume differs only by the sign of the removed material.
        var result = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeEnd,
            axisPoint: new[] { 13d, 13d, 0d },
            axisDirection: new[] { 0d, 0d, 1d },
            radiusMm: 3d,
            Planes, Normals);

        Assert.False(result.Adjoins);
        Assert.Equal("wrong_distance", result.Code);
        Assert.Equal(3d, result.ExpectedMm);
        Assert.NotNull(result.MeasuredMm);
        Assert.True(result.MeasuredMm > 30d);
    }

    [Fact]
    public void AxisNotParallelToTheEdge_IsRefused()
    {
        var result = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeEnd,
            axisPoint: new[] { 47d, -37d, 0d },
            axisDirection: new[] { 1d, 0d, 0d },
            radiusMm: 3d,
            Planes, Normals);

        Assert.False(result.Adjoins);
        Assert.Equal("not_parallel", result.Code);
    }

    [Fact]
    public void SignOfThePlaneNormalDoesNotMatter()
    {
        // The distance to a plane is taken in absolute value, so an inward normal answers the same as an
        // outward one: the rule must not depend on an orientation the reader may not have resolved.
        var result = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeEnd,
            axisPoint: new[] { 47d, -37d, 0d },
            axisDirection: new[] { 0d, 0d, 1d },
            radiusMm: 3d,
            Planes,
            new[] { new[] { -1d, 0d, 0d }, new[] { 0d, -1d, 0d } });

        Assert.True(result.Adjoins);
    }

    [Fact]
    public void UnreadDirectionOrCoincidentEdgeEnds_IsNotAPlacementFinding()
    {
        // "Could not read" is not "the surface is elsewhere": the two must never share a code.
        var unread = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeEnd, new[] { 47d, -37d, 0d }, new[] { 0d, 0d, 0d }, 3d, Planes, Normals);
        Assert.Equal("not_read", unread.Code);

        var degenerate = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeStart, new[] { 47d, -37d, 0d }, new[] { 0d, 0d, 1d }, 3d, Planes, Normals);
        Assert.Equal("not_read", degenerate.Code);
    }

    [Fact]
    public void FewerThanTwoAdjacentFaces_IsNamed_NotGuessed()
    {
        var result = EdgeSurfaceMatch.FilletAgainstEdge(
            EdgeStart, EdgeEnd, new[] { 47d, -37d, 0d }, new[] { 0d, 0d, 1d }, 3d,
            new[] { new[] { 50d, 0d, 0d } }, new[] { new[] { 1d, 0d, 0d } });

        Assert.False(result.Adjoins);
        Assert.Equal("no_adjacent_faces", result.Code);
    }

    [Fact]
    public void ChamferOnTheRequestedCorner_Adjoins()
    {
        // 2×2 on the corner (50,−40): the chamfer plane is x − y = 88, i.e. the normal (1,−1,0) through
        // (48,−40). Its intersections with x = 50 and y = −40 sit exactly 2 mm from the edge.
        var result = EdgeSurfaceMatch.ChamferAgainstEdge(
            EdgeStart, EdgeEnd,
            facePoint: new[] { 48d, -40d, 5d },
            faceNormal: new[] { 1d, -1d, 0d },
            distance1Mm: 2d,
            distance2Mm: 2d,
            Planes, Normals);

        Assert.True(result.Adjoins);
        Assert.Equal(2d, result.MeasuredMm!.Value, 6);
    }

    [Fact]
    public void ChamferLegsMaySwapFaces()
    {
        // A 2×4 chamfer cuts the two faces at 2 and 4 in either order; which leg lands on which face is
        // what `direction` selects, and the placement is the same either way.
        var result = EdgeSurfaceMatch.ChamferAgainstEdge(
            EdgeStart, EdgeEnd,
            facePoint: new[] { 46d, -40d, 5d },   // x − 2y = 126: through (50,−38) and (46,−40)
            faceNormal: new[] { 1d, -2d, 0d },
            distance1Mm: 4d,
            distance2Mm: 2d,
            Planes, Normals);

        Assert.True(result.Adjoins);
        Assert.Equal(2d, result.MeasuredMm!.Value, 6);   // the first adjacent face carries the 2 mm leg
    }

    [Fact]
    public void ChamferMovedToAnotherCorner_IsRefused()
    {
        // The reflex corner's chamfer (x + y = 22) measured against the requested edge: it cuts x = 50 at
        // y = −28, twelve millimetres from the edge that was asked for.
        var result = EdgeSurfaceMatch.ChamferAgainstEdge(
            EdgeStart, EdgeEnd,
            facePoint: new[] { 10d, 12d, 5d },
            faceNormal: new[] { 1d, 1d, 0d },
            distance1Mm: 2d,
            distance2Mm: 2d,
            Planes, Normals);

        Assert.False(result.Adjoins);
        Assert.Equal("wrong_distance", result.Code);
    }

    [Fact]
    public void ChamferFaceParallelToTheEdgeIsNotAChamferOnIt()
    {
        // A face whose plane is NOT parallel to the edge cannot cut the corner along it.
        var result = EdgeSurfaceMatch.ChamferAgainstEdge(
            EdgeStart, EdgeEnd,
            facePoint: new[] { 48d, -40d, 5d },
            faceNormal: new[] { 0d, 0d, 1d },
            distance1Mm: 2d,
            distance2Mm: 2d,
            Planes, Normals);

        Assert.False(result.Adjoins);
        Assert.Equal("not_parallel", result.Code);
    }

    [Fact]
    public void ChamferFaceParallelToAnAdjacentFace_IsNamed()
    {
        // No intersection line exists at all, so no leg can be measured — a named gap, not a wrong leg.
        var result = EdgeSurfaceMatch.ChamferAgainstEdge(
            EdgeStart, EdgeEnd,
            facePoint: new[] { 48d, -40d, 5d },
            faceNormal: new[] { 1d, 0d, 0d },
            distance1Mm: 2d,
            distance2Mm: 2d,
            Planes, Normals);

        Assert.False(result.Adjoins);
        Assert.Equal("not_parallel", result.Code);
    }

    /// <summary>The distance helper is the one the whole rule rests on, so it is checked against a case
    /// whose answer is known by construction.</summary>
    [Fact]
    public void DistanceToLine_IsPerpendicular_NotAlongTheLine()
    {
        var direction = new[] { 0d, 0d, 1d };
        Assert.Equal(5d, EdgeSurfaceMatch.DistanceToLine(
            new[] { 3d, 4d, 100d }, new[] { 0d, 0d, 0d }, direction), 9);
    }

    /// <summary>Which face APPEARED on the body is decided by this comparison, so the two readings that
    /// must answer the same and the one that must not are both checked.</summary>
    [Fact]
    public void SamePlane_IgnoresTheNormalSign_ButNotAnOffset()
    {
        // One plane read twice: normal (1,−1,0) through (48,−40) and the opposite normal through another
        // point of the SAME plane.
        Assert.True(EdgeSurfaceMatch.SamePlane(
            new[] { 48d, -40d, 5d }, new[] { 1d, -1d, 0d },
            new[] { 50d, -38d, -7d }, new[] { -1d, 1d, 0d }));

        // A parallel plane 2·√2/2 mm away is a DIFFERENT face — the neighbour of the chamfer face.
        Assert.False(EdgeSurfaceMatch.SamePlane(
            new[] { 48d, -40d, 5d }, new[] { 1d, -1d, 0d },
            new[] { 46d, -40d, 5d }, new[] { 1d, -1d, 0d }));
    }

    [Fact]
    public void VariableRadiusSection_OnTheRequestedEdge_Adjoins()
    {
        // The R3 fillet at the requested corner: its section centre is 3 mm from both planes.
        var result = EdgeSurfaceMatch.VariableRadiusSectionAgainstEdge(
            new[] { 47d, -37d, 5d }, 3d, Planes, Normals);

        Assert.True(result.Adjoins);
    }

    [Fact]
    public void VariableRadiusSection_OnAParallelForeignEdge_IsNamed()
    {
        // A fillet built on a parallel edge of the same length: the centre is the right distance from
        // one plane and far from the other — the volume and the radius alone would not notice.
        var result = EdgeSurfaceMatch.VariableRadiusSectionAgainstEdge(
            new[] { 47d, -3d, 5d }, 3d, Planes, Normals);

        Assert.False(result.Adjoins);
        Assert.Equal("wrong_distance", result.Code);
    }

    [Fact]
    public void VariableRadiusSection_AtANonRightAngle_Adjoins()
    {
        // Two planes at 60 degrees: the centre on the bisector at 2r from the vertex is r from both.
        const double radius = 2d;
        var planes = new IReadOnlyList<double>[]
        {
            new[] { 0d, 0d, 0d },
            new[] { 0d, 0d, 0d },
        };
        var normals = new IReadOnlyList<double>[]
        {
            new[] { 0d, 1d, 0d },
            new[] { -Math.Sqrt(3d) / 2d, 0.5d, 0d },
        };
        var center = new[] { radius * Math.Sqrt(3d), radius, 0d };

        var result = EdgeSurfaceMatch.VariableRadiusSectionAgainstEdge(center, radius, planes, normals);

        Assert.True(result.Adjoins);
    }

    [Fact]
    public void VariableRadiusSection_WithAnUnreadPlaneOrRadius_IsNotChecked()
    {
        var onePlane = new IReadOnlyList<double>[] { new[] { 50d, 0d, 0d } };
        var oneNormal = new IReadOnlyList<double>[] { new[] { 1d, 0d, 0d } };
        var missing = EdgeSurfaceMatch.VariableRadiusSectionAgainstEdge(
            new[] { 47d, -37d, 5d }, 3d, onePlane, oneNormal);
        Assert.False(missing.Adjoins);
        Assert.Equal("no_adjacent_faces", missing.Code);

        var unread = EdgeSurfaceMatch.VariableRadiusSectionAgainstEdge(
            new[] { 47d, -37d, 5d }, double.NaN, Planes, Normals);
        Assert.False(unread.Adjoins);
        Assert.Equal("not_read", unread.Code);
    }

    [Fact]
    public void FullFilletAxis_IsCheckedAgainstAllThreeRequestedPlanes()
    {
        // Wedge (0,0)-(100,0)-(100,30)-(0,10), extruded in z: the two side planes and both end planes.
        const double radiusAtX0 = 5.495097567963924;
        const double radiusAtX100 = 13.514707296108227;
        var bottom = new[] { 0d, 0d, 0d };
        var bottomNormal = new[] { 0d, 1d, 0d };
        var sloped = new[] { 0d, 10d, 0d };
        var slopedNormal = new[] { -0.2d, 1d, 0d };
        var end100 = new[] { 100d, 0d, 0d };
        var end0 = new[] { 0d, 0d, 0d };
        var endNormal = new[] { 1d, 0d, 0d };
        var zAxis = new[] { 0d, 0d, 1d };

        var atX100 = new IReadOnlyList<double>[] { bottom, sloped, end100 };
        var atX0 = new IReadOnlyList<double>[] { bottom, sloped, end0 };
        var normals = new IReadOnlyList<double>[] { bottomNormal, slopedNormal, endNormal };

        // The kernel built the circle tangent to x=0 (radius 5.495098) while x=100 was requested.
        var wrongEnd = EdgeSurfaceMatch.FullFilletAxisAgainstPlanes(
            new[] { radiusAtX0, radiusAtX0, 0d }, zAxis, radiusAtX0, atX100, normals);
        Assert.False(wrongEnd.Adjoins);
        Assert.Equal("wrong_distance", wrongEnd.Code);

        var sameEnd = EdgeSurfaceMatch.FullFilletAxisAgainstPlanes(
            new[] { radiusAtX0, radiusAtX0, 0d }, zAxis, radiusAtX0, atX0, normals);
        Assert.True(sameEnd.Adjoins);

        var askedX100 = EdgeSurfaceMatch.FullFilletAxisAgainstPlanes(
            new[] { 100d - radiusAtX100, radiusAtX100, 0d }, zAxis, radiusAtX100, atX100, normals);
        Assert.True(askedX100.Adjoins);
    }
}
