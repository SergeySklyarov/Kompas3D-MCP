using KompasMcp.Contracts;
using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The rules the "the box grew" check of a rib is decided by when COM cannot be asked.</summary>
/// <remarks>WHY. The check compared the DOCUMENT box, so a rib added inside one body of a two-body part was
/// declared failed while the volume confirmed it (the measured two-body rib case, row R1.reg_017). The rule now
/// points at the box of the body that took the material and separates three cases: grew (pass), shrank (fail),
/// still (fail only in a one-body part, inapplicable in a multi-body one).
/// History: docs/decisions/ribs.md#bounds-body</remarks>
public class BodyBoxGrowthTests
{
    [Fact]
    public void BodyGrew_Passes()
    {
        var verdict = BodyBoxGrowth.Compare(
            Box(0d, -15d, 0d, 40d, 15d, 20d),
            Box(0d, -15d, 0d, 40d, 15d, 40d),
            out var grown,
            out var shrunk);

        Assert.Equal(BodyBoxGrowth.Verdict.Grew, verdict);
        Assert.Equal(new[] { "z max" }, grown);
        Assert.Empty(shrunk);
    }

    /// <summary>The measured case: the growth stays inside the box another body already spans.</summary>
    [Fact]
    public void GrowthInsideAnotherBodysBox_StillPasses()
    {
        // The document box is z 0..120 before AND after (another body holds it); the target body's own box
        // went 20 -> 40, and that is what the check reads.
        var verdict = BodyBoxGrowth.Compare(
            Box(0d, -15d, 0d, 40d, 15d, 20d),
            Box(0d, -15d, 0d, 40d, 15d, 40d),
            out _,
            out _);

        Assert.Equal(BodyBoxGrowth.Verdict.Grew, verdict);
    }

    /// <summary>Material placed wholly inside the body moves no box: inapplicable, not failed.</summary>
    [Fact]
    public void StillBox_IsNotAFailureInAMultiBodyPart()
    {
        var verdict = BodyBoxGrowth.Compare(
            Box(0d, 0d, 0d, 80d, 60d, 120d),
            Box(0d, 0d, 0d, 80d, 60d, 120d),
            out _,
            out _);

        Assert.Equal(BodyBoxGrowth.Verdict.Still, verdict);
        Assert.False(BodyBoxGrowth.StillBoxIsFailure(bodiesBefore: 2));
        Assert.True(BodyBoxGrowth.StillBoxIsFailure(bodiesBefore: 1));
    }

    [Fact]
    public void ShrunkAxis_Fails()
    {
        var verdict = BodyBoxGrowth.Compare(
            Box(0d, 0d, 0d, 40d, 30d, 20d),
            Box(0d, 0d, 0d, 40d, 30d, 18d),
            out _,
            out var shrunk);

        Assert.Equal(BodyBoxGrowth.Verdict.Shrank, verdict);
        Assert.Equal(new[] { "z" }, shrunk);
    }

    [Fact]
    public void UnreadBox_IsNotAComparison()
    {
        var after = Box(0d, 0d, 0d, 1d, 1d, 1d);
        Assert.Equal(BodyBoxGrowth.Verdict.NotRead,
            BodyBoxGrowth.Compare(null, after, out _, out _));

        // The kernel answers an unread body with service corners; they are not a measurement.
        Assert.Equal(BodyBoxGrowth.Verdict.NotRead,
            BodyBoxGrowth.Compare(
                Box(0d, 0d, 0d, 1d, 1d, 1d),
                Box(2e300, 2e300, 2e300, 2e300, 2e300, 2e300),
                out _,
                out _));
    }

    /// <summary>The help page does not promise which corner comes first, so inverted corners are one box.</summary>
    [Fact]
    public void CornersOfTheBox_AreNormalised()
    {
        var verdict = BodyBoxGrowth.Compare(
            Box(40d, 15d, 20d, 0d, -15d, 0d),
            Box(40d, 15d, 40d, 0d, -15d, 0d),
            out var grown,
            out _);

        Assert.Equal(BodyBoxGrowth.Verdict.Grew, verdict);
        Assert.Equal(new[] { "z max" }, grown);
    }

    private static BoundingBoxDto Box(double x1, double y1, double z1, double x2, double y2, double z2) =>
        new(new[] { x1, y1, z1 }, new[] { x2, y2, z2 });
}
