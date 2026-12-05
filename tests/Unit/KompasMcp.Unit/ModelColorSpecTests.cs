using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The documented table of <c>UseColor</c> values per object kind, and the range rule of the
/// optical properties.</summary>
/// <remarks>INVARIANT: a value the help does not list for the object kind is refused BEFORE the write, so
/// this table is the single place that decides it. DOC: <c>icolorparam7_usecolor.html</c> —
/// «Верхний компонент: useColorOur», «Вставка в сборку: useColorOur/useColorOwner/useColorSource»,
/// «Тело: useColorOur/useColorSource»; <c>usecolor.html</c> — the numbers behind the names.
/// History: docs/decisions/adapter-core.md#model-color</remarks>
public sealed class ModelColorSpecTests
{
    [Fact]
    public void AllowedUsesFollowTheHelpTable()
    {
        Assert.Equal(new[] { ColorUse.Own }, ModelColorSpec.AllowedUses(ColorTarget.Part));
        Assert.Equal(new[] { ColorUse.Own, ColorUse.Owner, ColorUse.Source },
            ModelColorSpec.AllowedUses(ColorTarget.Component));
        Assert.Equal(new[] { ColorUse.Own, ColorUse.Source }, ModelColorSpec.AllowedUses(ColorTarget.Body));
    }

    /// <summary>A value documented for ANOTHER kind is not silently accepted for this one.</summary>
    [Theory]
    [InlineData(ColorTarget.Part, ColorUse.Owner, false)]
    [InlineData(ColorTarget.Part, ColorUse.Source, false)]
    [InlineData(ColorTarget.Body, ColorUse.Owner, false)]
    [InlineData(ColorTarget.Component, ColorUse.Owner, true)]
    [InlineData(ColorTarget.Body, ColorUse.Source, true)]
    public void AllowsUseIsPerKind(ColorTarget target, ColorUse use, bool expected) =>
        Assert.Equal(expected, ModelColorSpec.AllowsUse(target, use));

    /// <summary><c>useColorLayer</c> is a documented member of the enumeration and is listed for none of
    /// the three addressed kinds, so it must be refused for all of them.</summary>
    [Fact]
    public void LayerIsListedForNoneOfTheAddressedKinds()
    {
        foreach (var target in Enum.GetValues<ColorTarget>())
        {
            Assert.False(ModelColorSpec.AllowsUse(target, ColorUse.Layer), target.ToString());
        }
    }

    [Fact]
    public void AllAddressedKindsAreOnTheOpticsList()
    {
        foreach (var target in Enum.GetValues<ColorTarget>())
        {
            Assert.True(ModelColorSpec.AllowsOptics(target), target.ToString());
        }
    }

    /// <summary>«(от 0 до 1)» on every optical member: both bounds are inclusive, and a NaN or an
    /// infinity is not a value the property can hold.</summary>
    [Theory]
    [InlineData(0d, true)]
    [InlineData(1d, true)]
    [InlineData(0.4, true)]
    [InlineData(-0.001, false)]
    [InlineData(1.001, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void InRangeFollowsTheDocumentedBounds(double value, bool expected) =>
        Assert.Equal(expected, ModelColorSpec.InRange(value));

    [Fact]
    public void MatchesUsesTheToleranceAndNeverConfirmsAnUnreadValue()
    {
        Assert.True(ModelColorSpec.Matches(0.4, 0.4));
        Assert.True(ModelColorSpec.Matches(0.4, 0.4 + (ModelColorSpec.ObservationTolerance / 2)));
        Assert.False(ModelColorSpec.Matches(0.4, 0.4 + (ModelColorSpec.ObservationTolerance * 2)));
        Assert.False(ModelColorSpec.Matches(0.4, null));
    }

    /// <summary>MEASURED: the kernel stores an optic in steps of 0.01 — 0.375 reads back as 0.37 — so the
    /// tolerance must accept that value and still refuse a step-size-and-a-half error.</summary>
    [Fact]
    public void ToleranceCoversTheMeasuredStorageStep()
    {
        Assert.True(ModelColorSpec.Matches(0.375, 0.37));
        Assert.True(ModelColorSpec.Matches(0.37, 0.375));
        Assert.False(ModelColorSpec.Matches(0.4, 0.42));
    }

    /// <summary>The words are the wire names: the numbers must be the enumeration's own values, because
    /// the property takes them unchanged.</summary>
    [Theory]
    [InlineData(0, "own")]
    [InlineData(1, "owner")]
    [InlineData(2, "source")]
    [InlineData(3, "layer")]
    [InlineData(-1, "unknown")]
    [InlineData(7, "unknown")]
    public void UseNameIsTheDocumentedEnumeration(int value, string expected) =>
        Assert.Equal(expected, ModelColorSpec.UseName(value));

    [Fact]
    public void TheEnumerationKeepsItsNumbers()
    {
        // The numbers are the enumeration's: a renumbering would silently report another mode.
        Assert.Equal(0, (int)ColorUse.Own);
        Assert.Equal(1, (int)ColorUse.Owner);
        Assert.Equal(2, (int)ColorUse.Source);
        Assert.Equal(3, (int)ColorUse.Layer);
    }
}
