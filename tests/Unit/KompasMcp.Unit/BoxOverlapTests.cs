using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The box rule a technical-requirements block is checked against.</summary>
/// <remarks>The block and the view are both four numbers in sheet mm, so a substituted pair exercises the rule
/// without КОМПАС. TEST: touching is not an overlap — otherwise every view that ends where the block begins
/// would be reported. History: docs/decisions/drawings.md#technical-demand-position</remarks>
public class BoxOverlapTests
{
    [Fact]
    public void OverlappingBoxes_AreAnOverlap()
    {
        Assert.True(BoxOverlap.Intersects([0, 0, 100, 50], [50, 25, 150, 75]));
    }

    [Fact]
    public void TouchingBoxes_AreNotAnOverlap()
    {
        Assert.False(BoxOverlap.Intersects([0, 0, 100, 50], [100, 0, 200, 50]));
    }

    [Fact]
    public void CornerPairsAreNormalised_SoTheOrderOfTheNumbersDoesNotMatter()
    {
        Assert.True(BoxOverlap.Intersects([100, 50, 0, 0], [0, 0, 10, 10]));
    }

    [Fact]
    public void AReadingThatIsNotFourNumbers_IsNotAnOverlap()
    {
        Assert.False(BoxOverlap.Intersects(null, [0, 0, 10, 10]));
        Assert.False(BoxOverlap.Intersects([0, 0, 10], [0, 0, 10, 10]));
    }
}
