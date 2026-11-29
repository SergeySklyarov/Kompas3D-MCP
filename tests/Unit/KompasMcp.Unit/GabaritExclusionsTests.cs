using KompasMcp.Contracts;
using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The box compared WITH the document's visibility settings against the box read without them.</summary>
/// <remarks>WHY IT IS TESTED WITHOUT KOMPAS. The rule decides whether an answer warns that material of a
/// hidden component lies outside the published box; a rule that fires on a rounding difference would warn
/// on every assembly, and one that stays silent would leave the client's contradiction unexplained.
/// DOC: <c>kspart_getgabarit.html</c> — «customizable — TRUE — с учетом настроек видимости, FALSE — без
/// учета». History: docs/decisions/assembly.md#gabarit-visible-scope</remarks>
public class GabaritExclusionsTests
{
    private static readonly double[] PublishedMin = [0, 0, -139];
    private static readonly double[] PublishedMax = [430, 85, 143];

    [Fact]
    public void TheSameBoxProvesNothing()
    {
        Assert.Empty(GabaritExclusions.Outside(
            PublishedMin, PublishedMax, PublishedMin.ToArray(), PublishedMax.ToArray()));
    }

    [Fact]
    public void AVisibilityHiddenLidNamesTheAxisAndBothRanges()
    {
        // MEASURED: the saved A7 assembly answers Y 0..85 with the visibility settings and Y 0..90
        // without them — the lid is 85..90 mm long on Y.
        var outside = GabaritExclusions.Outside(
            PublishedMin, PublishedMax, new double[] { 0, 0, -139 }, new double[] { 430, 90, 143 });

        var only = Assert.Single(outside);
        Assert.Contains("Y", only, StringComparison.Ordinal);
        Assert.Contains("0..90", only, StringComparison.Ordinal);
        Assert.Contains("0..85", only, StringComparison.Ordinal);
        // The other two axes matched, so they are not named: a warning that lists everything is noise.
        Assert.DoesNotContain("X", only, StringComparison.Ordinal);
    }

    [Fact]
    public void ADifferenceInsideTheToleranceIsNotAWarning()
    {
        // A kernel that rounds a corner by a micron must not produce a claim about hidden material.
        var outside = GabaritExclusions.Outside(
            PublishedMin, PublishedMax,
            new double[] { 0, 0, -139 }, new double[] { 430, 85 + GabaritExclusions.ToleranceMm / 2, 143 });
        Assert.Empty(outside);
    }

    [Fact]
    public void ANegativeZeroCornerIsPublishedAsZero()
    {
        // MEASURED: the kernel answers a corner at the origin as -3.15e-30, and "-0..85" in a client
        // message reads as a defect rather than as the origin.
        var outside = GabaritExclusions.Outside(
            PublishedMin, PublishedMax, new double[] { -3.1554436208840472e-30, 0, -139 },
            new double[] { 430, 90, 143 });

        var only = Assert.Single(outside);
        Assert.Contains("Y: 0..90", only, StringComparison.Ordinal);
        Assert.DoesNotContain("-0", only, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnreadBoxNamesNothing()
    {
        Assert.Empty(GabaritExclusions.Outside(null, null, PublishedMin, PublishedMax));
        Assert.Empty(GabaritExclusions.Outside(PublishedMin, PublishedMax, null, new double[] { 0, 90, 0 }));
        Assert.Empty(GabaritExclusions.Outside(
            new double[] { 0, 0 }, PublishedMax, PublishedMin, PublishedMax));
    }

    [Fact]
    public void AnExcludedComponentTravelsWithItsFlagAndItsReference()
    {
        // The published row must let a caller pass the reference back to the component tools; a row
        // without one is allowed ONLY as null (an excluded instance has no API7 view) with the reason in
        // the warnings.
        var row = new GabaritExcludedComponentDto(
            "component:11111111111111111111111111111111", "A5 · съёмная верхняя крышка", "hidden", 1);
        Assert.Equal("hidden", row.Reason);
        Assert.Equal(1, row.BodyCount);
        Assert.NotNull(row.ComponentRef);
    }
}
