using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: the plane hint carries ONE sign in front of the offset number, and a zero offset
/// is not shown at all.</summary>
/// <remarks>MEASURED defect (customer SSZ2, KMCP-04): <c>create_sketch</c> with
/// <c>plane={base:"xz", offset_mm:-123.2}</c> answered «XZ +-123.2 mm».
/// History: docs/decisions/adapter-sketch.md#sketch-plane-label</remarks>
public sealed class SketchPlaneLabelTests
{
    [Fact]
    public void NegativeOffsetCarriesOneMinus()
    {
        Assert.Equal("XZ -123.2 mm", SketchPlaneLabel.Describe("xz", -123.2d));
    }

    [Fact]
    public void PositiveOffsetCarriesOnePlus()
    {
        Assert.Equal("XY +5 mm", SketchPlaneLabel.Describe("xy", 5d));
    }

    [Fact]
    public void ZeroOffsetIsNotShown()
    {
        Assert.Equal("XZ", SketchPlaneLabel.Describe("xz", 0d));
        Assert.Equal("XZ", SketchPlaneLabel.Describe("xz", 1e-12d));
    }

    [Fact]
    public void MissingBaseStaysNamedAsPlane()
    {
        Assert.Equal("PLANE +2 mm", SketchPlaneLabel.Describe(null, 2d));
    }
}
