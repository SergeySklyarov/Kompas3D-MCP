using KompasMcp.Domain.Bom;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: a detail is a leaf of the BOM tree, so its missing component collection is its
/// normal state; only a document that was not read as a detail keeps the "components not listed" note.</summary>
/// <remarks>DOC: <c>ksdocument3d_isdetail.html</c> — «TRUE - деталь, FALSE - сборка».
/// History: docs/decisions/bom.md#bom-tool</remarks>
public sealed class BomWalkLeafTests
{
    [Fact]
    public void DetailIsLeafAndDoesNotExpectComponents()
    {
        Assert.True(BomWalkLeaf.IsLeaf(true));
        Assert.False(BomWalkLeaf.ExpectsComponents(true));
    }

    [Fact]
    public void AssemblyExpectsComponents()
    {
        Assert.False(BomWalkLeaf.IsLeaf(false));
        Assert.True(BomWalkLeaf.ExpectsComponents(false));
    }

    [Fact]
    public void UnreadKindKeepsTheNote()
    {
        // A kind that could not be read is not a detail: silence would report the tree as complete.
        Assert.True(BomWalkLeaf.ExpectsComponents(null));
        Assert.False(BomWalkLeaf.IsLeaf(null));
    }
}
