using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The advice a caption-overlap warning carries, per dimension type.</summary>
/// <remarks>The defect it holds: the warning told the client to move <c>position</c> for a
/// <c>diametral</c> dimension, whose own schema refuses that field. TEST: no CAD session — the text is a
/// pure function of the type. History: docs/decisions/drawings.md#text-overlap</remarks>
public class DimensionCaptionAdviceTests
{
    [Fact]
    public void Diametral_DoesNotOfferPosition()
    {
        var advice = DimensionCaptionAdvice.For("diametral");
        Assert.DoesNotContain("Сдвиньте position", advice, StringComparison.Ordinal);
        Assert.Contains("НЕТ", advice, StringComparison.Ordinal);
        Assert.Contains("kompas_edit_view", advice, StringComparison.Ordinal);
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
