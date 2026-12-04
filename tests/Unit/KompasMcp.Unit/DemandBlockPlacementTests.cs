using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Where the technical-requirements block sits on its sheet: the four numbers the kernel
/// reports for the block and for the free area, and the move into the free area's top-left corner.</summary>
/// <remarks>TEST: only numbers go in, so a substituted reading exercises every branch without КОМПАС.
/// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
public class DemandBlockPlacementTests
{
    /// <summary>The A4 sheet as the acceptance drawing reported it: free area x[20..205] y[60..278].</summary>
    private static readonly double[] Frames = { 20d, 60d, 205d, 278d };

    [Fact]
    public void WithinSheet_IsTrueForABlockInsideTheFreeArea()
    {
        Assert.True(DemandBlockPlacement.WithinSheet(new[] { 30d, 70d, 130d, 200d }, Frames));
    }

    /// <summary>The defect: the block sat at X = −166 mm, outside the frame on every side but the top.</summary>
    [Fact]
    public void WithinSheet_IsFalseForTheMeasuredBlockOutsideTheFrame()
    {
        Assert.False(DemandBlockPlacement.WithinSheet(new[] { -180d, 20d, -5d, 277d }, Frames));
    }

    /// <summary>A block exactly on the frame is not "outside": the comparison carries a tolerance.</summary>
    [Fact]
    public void WithinSheet_AcceptsABlockSittingExactlyOnTheFrame()
    {
        Assert.True(DemandBlockPlacement.WithinSheet(new[] { 20d, 60d, 205d, 278d }, Frames));
    }

    /// <summary>The four numbers are corner PAIRS — {0,2} is X and {1,3} is Y — in either order.</summary>
    [Fact]
    public void WithinSheet_ReadsTheFourNumbersAsCornerPairsInEitherOrder()
    {
        Assert.True(DemandBlockPlacement.WithinSheet(
            new[] { 130d, 200d, 30d, 70d }, new[] { 205d, 278d, 20d, 60d }));
    }

    /// <summary>A reading without four numbers is a NAMED gap (null), never "outside the sheet".</summary>
    [Fact]
    public void WithinSheet_IsNullWhenAReadingDidNotCarryFourNumbers()
    {
        Assert.Null(DemandBlockPlacement.WithinSheet(new[] { 30d, 70d }, Frames));
        Assert.Null(DemandBlockPlacement.WithinSheet(null, Frames));
        Assert.Null(DemandBlockPlacement.WithinSheet(new[] { 30d, 70d, 130d, 200d }, null));
    }

    [Fact]
    public void Describe_NamesTheBlockAndTheSheetBounds()
    {
        var text = DemandBlockPlacement.Describe(new[] { -180d, 20d, -5d, 277d }, Frames);

        Assert.Contains("блок x[-180.0..-5.0] y[20.0..277.0]", text, StringComparison.Ordinal);
        Assert.Contains("лист x[20.0..205.0] y[60.0..278.0]", text, StringComparison.Ordinal);
    }

    /// <summary>The answer says the numbers are the block's gabarits and NOT the drawn text's bounds:
    /// that misreading was the reported defect (an A4 block filling the whole free height).</summary>
    [Fact]
    public void DescribeDemand_NamesTheGabaritsAsNotTheTextBounds()
    {
        var text = DemandBlockPlacement.DescribeDemand(new[] { 20d, 60d, 195d, 278d }, Frames);

        Assert.Contains("блок x[20.0..195.0] y[60.0..278.0]", text, StringComparison.Ordinal);
        Assert.Contains(
            "габарит блока (BlocksGabarits), а не границы нарисованного текста", text, StringComparison.Ordinal);
        Assert.Contains("у нижней границы блока", text, StringComparison.Ordinal);
        Assert.Contains("не читаются документированным маршрутом", text, StringComparison.Ordinal);
    }

    /// <summary>The measured failure: a 175 x 257 block on free y[60..278] is clamped to the free height and
    /// anchored at its bottom edge, so the text sits above the stamp instead of over it.</summary>
    [Fact]
    public void FitAboveStamp_ClampsTheBlockToTheFreeAreaAndSitsItOnTheBottomEdge()
    {
        var fitted = DemandBlockPlacement.FitAboveStamp(new[] { 20d, 21d, 195d, 278d }, Frames);

        Assert.Equal(new[] { 20d, 60d, 195d, 278d }, fitted);
    }

    /// <summary>A block that already fits keeps its size and only moves.</summary>
    [Fact]
    public void FitAboveStamp_KeepsABlockThatFits()
    {
        var fitted = DemandBlockPlacement.FitAboveStamp(new[] { -180d, 100d, -5d, 125d }, Frames);

        Assert.Equal(new[] { 20d, 60d, 195d, 85d }, fitted);
    }

    /// <summary>MEASURED: two blocks are FOUR numbers each; the union is one box over both.</summary>
    [Fact]
    public void Union_MergesTheFourNumberBoxesOfEveryBlock()
    {
        var union = DemandBlockPlacement.Union(new[]
        {
            20d, 60d, 100d, 200d,
            105d, 60d, 195d, 278d,
        });

        Assert.Equal(new[] { 20d, 60d, 195d, 278d }, union);
    }

    [Fact]
    public void Union_KeepsASingleBlockAsItIs()
    {
        var union = DemandBlockPlacement.Union(new[] { 20d, 60d, 195d, 278d });

        Assert.Equal(new[] { 20d, 60d, 195d, 278d }, union);
    }

    [Theory]
    [InlineData(new double[0], null)]
    [InlineData(new[] { 1d, 2d, 3d, 4d }, 1)]
    [InlineData(new[] { 1d, 2d, 3d, 4d, 5d, 6d, 7d, 8d }, 2)]
    [InlineData(new[] { 1d, 2d, 3d, 4d, 5d, 6d }, null)]
    public void BlockCount_CountsWholeBoxesOrNothing(double[] gabarits, int? expected)
    {
        Assert.Equal(expected, DemandBlockPlacement.BlockCount(gabarits));
    }

    [Fact]
    public void UnionOfABadShapeIsNull()
    {
        Assert.Null(DemandBlockPlacement.Union(new[] { 1d, 2d, 3d, 4d, 5d, 6d }));
        Assert.Null(DemandBlockPlacement.Union(Array.Empty<double>()));
    }
}
