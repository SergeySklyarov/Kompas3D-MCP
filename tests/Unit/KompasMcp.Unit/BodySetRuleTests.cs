using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: a glue feature's body set is judged by the MATERIAL, so a fusion (fewer bodies, more
/// volume) is a permitted result and an unchanged count with no material is a failure.</summary>
/// <remarks>MEASURED (customer card): <c>kompas_loft</c> glued a patch onto a 58-body part, the kernel fused
/// it (57 bodies, +60 960 mm³), and the old criterion reported <c>body_count_kept.passed=false</c> next to a
/// status of <c>succeeded</c>. History: docs/decisions/adapter-features.md#body-set-outcome</remarks>
public sealed class BodySetRuleTests
{
    [Fact]
    public void FusionWithMaterialIsMergedAndConfirmed()
    {
        var change = BodySetRule.Classify(58, 57, 1000d, 61_960d);

        Assert.Equal(BodySetChange.Merged, change);
        Assert.True(BodySetRule.Confirmed(change));
        Assert.Contains("слились", BodySetRule.Describe(change));
    }

    [Fact]
    public void SameCountWithMaterialIsGluedAndConfirmed()
    {
        var change = BodySetRule.Classify(1, 1, 40_000d, 54_000d);

        Assert.Equal(BodySetChange.Glued, change);
        Assert.True(BodySetRule.Confirmed(change));
    }

    [Fact]
    public void ExtraBodyWithMaterialIsSplitAndConfirmed()
    {
        var change = BodySetRule.Classify(1, 2, 40_000d, 54_000d);

        Assert.Equal(BodySetChange.Split, change);
        Assert.True(BodySetRule.Confirmed(change));
    }

    [Fact]
    public void LossOfABodyWithoutMaterialIsNotConfirmed()
    {
        var change = BodySetRule.Classify(3, 2, 1000d, 1000d);

        Assert.Equal(BodySetChange.Stalled, change);
        Assert.False(BodySetRule.Confirmed(change));
    }

    [Fact]
    public void GrowthInsideTheMeasurementNoiseIsNotMaterial()
    {
        // The floor is the measured noise of a reading, not a taste: a delta at the relative noise of the
        // body is not "material added", so it cannot turn a lost body into a fusion.
        var change = BodySetRule.Classify(2, 1, 1e6d, 1e6d + 1e-4d);

        Assert.Equal(BodySetChange.Stalled, change);
        Assert.False(BodySetRule.Confirmed(change));
    }

    [Fact]
    public void UnreadVolumeIsNotAClassification()
    {
        var change = BodySetRule.Classify(1, 1, 40_000d, null);

        Assert.Equal(BodySetChange.Unread, change);
        Assert.False(BodySetRule.Confirmed(change));
    }

    [Fact]
    public void ExpectationNamesBothAcceptedClasses()
    {
        // F8.1: on an empty part the observation says "появилось новое тело", so an expectation naming
        // only gluing contradicted it. One shared text must name every class the check accepts.
        Assert.Contains("новое тело", BodySetRule.Expected);
        Assert.Contains("сохранены", BodySetRule.Expected);
        Assert.Contains("слились", BodySetRule.Expected);
        Assert.Contains("новое тело", BodySetRule.Describe(BodySetChange.Split));
    }
}
