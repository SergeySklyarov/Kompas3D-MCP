using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The rule a rebuild-verifying mutation is judged by: a feature that was healthy and is broken
/// after the edit was broken BY the edit.</summary>
/// <remarks>WHY. A support change answered "accepted" by the kernel can leave the sketch without its base
/// plane, and reading only the call's return code reported success. The comparison lives away from COM so
/// the rule is held by tests, not by a live run.
/// History: docs/decisions/adapter-sketch.md#sketch-plane-order</remarks>
public class FeatureHealthChangeTests
{
    private static FeatureHealth Healthy(string key) => new(key, 0, true);

    [Fact]
    public void BrokenBy_ReportsAFeatureThatWasHealthyAndIsNot()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { Healthy("sketch"), Healthy("feature:0") },
            new[] { new FeatureHealth("sketch", 32, true), Healthy("feature:0") });

        Assert.Equal(new[] { "sketch" }, broken);
    }

    /// <summary>A document that ALREADY carries a kernel-marked feature is not blamed for it: only a new
    /// breakage is this mutation's answer.</summary>
    [Fact]
    public void BrokenBy_IgnoresAFeatureThatWasBrokenBefore()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { new FeatureHealth("sketch", 5, true), Healthy("feature:0") },
            new[] { new FeatureHealth("sketch", 5, true), Healthy("feature:0") });

        Assert.Empty(broken);
    }

    /// <summary>An invalid feature counts as broken, and a feature that is healthy again is not
    /// reported — the rule reads the AFTER state, not the history of the edit.</summary>
    [Fact]
    public void BrokenBy_ReadsInvalidityAndIgnoresRepairs()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { Healthy("sketch"), new FeatureHealth("feature:1", 0, false) },
            new[] { new FeatureHealth("sketch", 0, false), Healthy("feature:1") });

        Assert.Equal(new[] { "sketch" }, broken);
    }

    /// <summary>An unread validity is a gap, not health and not an error: a feature whose state could not
    /// be read must not turn into a refusal.</summary>
    [Fact]
    public void BrokenBy_TreatsUnreadValidityAsNotBroken()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { new FeatureHealth("sketch", 0, null) },
            new[] { new FeatureHealth("sketch", 0, null) });

        Assert.Empty(broken);
    }

    /// <summary>A feature that appeared with the mutation is judged on its own state: a fresh broken
    /// feature is named, which is what makes an unapplied rebuild visible.</summary>
    [Fact]
    public void BrokenBy_NamesANewBrokenFeature()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { Healthy("sketch") },
            new[] { Healthy("sketch"), new FeatureHealth("Бобышка:1", 9, true) });

        Assert.Equal(new[] { "Бобышка:1" }, broken);
    }

    /// <summary>Keys are NAMES, not positions: a mutation that inserts a feature shifts every later
    /// position, and a positional key would compare two different features.</summary>
    [Fact]
    public void BrokenBy_KeysByNameNotByPosition()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { Healthy("a"), Healthy("b") },
            new[] { Healthy("новый"), new FeatureHealth("a", 3, true), Healthy("b") });

        Assert.Equal(new[] { "a" }, broken);
    }

    /// <summary>The list is ordered and deduplicated, so two runs answer the same refusal text.</summary>
    [Fact]
    public void BrokenBy_IsOrderedAndDistinct()
    {
        var broken = FeatureHealthChange.BrokenBy(
            new[] { Healthy("b"), Healthy("a") },
            new[] { new FeatureHealth("b", 1, true), new FeatureHealth("a", 1, true), new FeatureHealth("b", 1, true) });

        Assert.Equal(new[] { "a", "b" }, broken);
    }}
