using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The advice a caption-overlap warning carries, per dimension type.</summary>
/// <remarks>The diametral advice now names the documented IDimensionParams shelf; older tokens stay
/// distinct from the linear/radial wording. TEST: no CAD session. History:
/// docs/decisions/drawings.md#text-overlap</remarks>
public class DimensionCaptionAdviceTests
{
    [Fact]
    public void Diametral_OffersTheDocumentedShelfPosition()
    {
        var advice = DimensionCaptionAdvice.For("diametral");
        Assert.Contains("Сдвиньте position", advice, StringComparison.Ordinal);
        Assert.Contains("ShelfAngle", advice, StringComparison.Ordinal);
        Assert.DoesNotContain("НЕТ", advice, StringComparison.Ordinal);
    }

    [Fact]
    public void Linear_And_Radial_NameTheFieldTheirSchemaHas()
    {
        Assert.Contains("X3/Y3", DimensionCaptionAdvice.For("linear"), StringComparison.Ordinal);
        Assert.Contains("ShelfX/ShelfY", DimensionCaptionAdvice.For("radial"), StringComparison.Ordinal);
    }

    [Fact]
    public void Type_IsReadCaseInsensitively_AndAnUnknownTypeGetsTheLinearWording()
    {
        Assert.Equal(DimensionCaptionAdvice.For("linear"), DimensionCaptionAdvice.For(" LINEAR "));
        Assert.Equal(DimensionCaptionAdvice.For("linear"), DimensionCaptionAdvice.For("something-else"));
    }
}
