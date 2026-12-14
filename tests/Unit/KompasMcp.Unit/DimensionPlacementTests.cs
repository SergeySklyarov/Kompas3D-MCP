using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Default dimension placement outside the contour and the caption-on-geometry rules.</summary>
/// <remarks>History: docs/decisions/drawings.md#dim-placement</remarks>
public class DimensionPlacementTests
{
    private static readonly double[] Contour = { 100d, 0d, 200d, 100d };

    [Fact]
    public void LinearPosition_PlacesTheLineBelowTheNearestEdge()
    {
        var point = DimensionPlacementRule.LinearPosition(
            Contour, new[] { 120d, 0d }, new[] { 180d, 0d }, Array.Empty<double[]>(),
            0d, 0d, 1d);

        Assert.NotNull(point);
        Assert.Equal(150d, point!.PositionViewMm[0], 6);
        Assert.Equal(-10d, point.PositionViewMm[1], 6);
        Assert.Equal("снизу", point.Side);
        Assert.Equal(DimensionPlacementRule.FirstLineOffsetMm, point.DistanceFromContourMm, 6);
    }

    [Fact]
    public void LinearPositionChoosesTheTopOnARoundingTie()
    {
        var point = DimensionPlacementRule.LinearPosition(
            new[] { 100d, 0d, 200d, 100.00000000000001d },
            new[] { 120d, 50d }, new[] { 180d, 50d }, Array.Empty<double[]>(),
            0d, 0d, 1d);

        Assert.NotNull(point);
        Assert.Equal(110d, point!.PositionViewMm[1], 6);
        Assert.Equal("сверху", point.Side);
    }

    [Fact]
    public void LinearPositionSkipsAnOccupiedLevel()
    {
        var point = DimensionPlacementRule.LinearPosition(
            Contour, new[] { 120d, 0d }, new[] { 180d, 0d },
            new[] { new[] { 150d, -10d } }, 0d, 0d, 1d);

        Assert.NotNull(point);
        Assert.Equal(-17d, point.PositionViewMm[1], 6);
        Assert.Equal(DimensionPlacementRule.FirstLineOffsetMm + DimensionPlacementRule.LevelStepMm,
            point!.DistanceFromContourMm, 6);
    }

    [Fact]
    public void RadialPositionClearsTheCaptionWidth()
    {
        var point = DimensionPlacementRule.RadialPosition(
            new[] { 0d, 0d, 100d, 100d }, new[] { 0d, 50d }, new[] { 10d, 50d },
            Array.Empty<double[]>(), 0d, 0d, 1d, extraOffsetMm: 10d);

        Assert.NotNull(point);
        Assert.Equal(120d, point!.PositionViewMm[0], 6);
        Assert.Equal(50d, point.PositionViewMm[1], 6);
        Assert.Equal("справа", point.Side);
        Assert.Equal(20d, point.DistanceFromContourMm, 6);
    }

    [Fact]
    public void CaptionOnGeometryFindsASegmentAcrossTheCaption()
    {
        var caption = SheetText.FromGabarit("80", DimensionTextKind.Linear, 1,
            new[] { 10d, 10d, 30d, 20d });
        var shape = new ViewGeometryShape
        {
            Kind = "line",
            Bounds = new[] { 0d, 15d, 40d, 15d },
            Segment = new[] { 0d, 15d, 40d, 15d },
        };

        var hit = Assert.Single(DimensionPlacementRule.CaptionOnGeometry(caption, new[] { shape }));
        Assert.Equal("caption_on_geometry", hit.Kind);
        Assert.Equal("line", hit.GeometryKind);
    }

    [Fact]
    public void CaptionOnGeometryDoesNotFindACaptionWhollyInsideACircle()
    {
        var caption = SheetText.FromGabarit("80", DimensionTextKind.Linear, 1,
            new[] { 10d, 10d, 20d, 20d });
        var shape = new ViewGeometryShape
        {
            Kind = "circle",
            Bounds = new[] { -100d, -100d, 100d, 100d },
            CenterX = 0d,
            CenterY = 0d,
            Radius = 100d,
        };

        Assert.Empty(DimensionPlacementRule.CaptionOnGeometry(caption, new[] { shape }));
    }

    [Fact]
    public void CaptionOnGeometryFindsACircleAcrossTheCaption()
    {
        var caption = SheetText.FromGabarit("80", DimensionTextKind.Linear, 1,
            new[] { 90d, 0d, 110d, 10d });
        var shape = new ViewGeometryShape
        {
            Kind = "circle",
            Bounds = new[] { -100d, -100d, 100d, 100d },
            CenterX = 0d,
            CenterY = 0d,
            Radius = 100d,
        };

        var hit = Assert.Single(DimensionPlacementRule.CaptionOnGeometry(caption, new[] { shape }));
        Assert.Equal("circle", hit.GeometryKind);
    }

    [Fact]
    public void LineInsideContourReportsALineThatCanBeMovedOut()
    {
        var caption = new SheetText
        {
            Label = "80",
            Kind = DimensionTextKind.Linear,
            ViewNumber = 1,
            AlongX = 1d,
            AlongY = 0d,
            AlongStartMm = 0d,
            AcrossNearMm = 0d,
            LengthMm = 0d,
            HeightMm = 0d,
            ViewX = 0d,
            ViewY = 0d,
            ViewScale = 1d,
            LinePointViewMm = new[] { 40d, 20d },
            Point1ViewMm = new[] { 10d, 0d },
            Point2ViewMm = new[] { 70d, 0d },
        };

        var hit = DimensionPlacementRule.LineInsideContour(caption, new[] { 0d, 0d, 100d, 100d });

        Assert.NotNull(hit);
        Assert.Equal("dimension_line_inside_contour", hit!.Kind);
        Assert.Equal("linear", hit.DimensionKind);
        Assert.Null(DimensionPlacementRule.LineInsideContour(
            caption with { LinePointViewMm = new[] { 40d, 120d } }, new[] { 0d, 0d, 100d, 100d }));
    }
}
