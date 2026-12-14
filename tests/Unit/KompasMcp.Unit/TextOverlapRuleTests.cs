using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Where a dimension's caption box is placed and which boxes collide.</summary>
/// <remarks>TEST: only published numbers go in, so every branch is exercised without КОМПАС.
/// History: docs/decisions/drawings.md#text-overlap</remarks>
public class TextOverlapRuleTests
{
    /// <summary>A horizontal linear dimension at a known place: view origin (130, 255), scale 1.</summary>
    private static DimensionTextInput Horizontal(
        double from, double to, double lineY, double width = 11.0804d, string label = "38,1") => new()
    {
        Label = label,
        Kind = DimensionTextKind.Linear,
        ViewNumber = 3,
        WidthMm = width,
        HeightMm = 7.3819d,
        ViewX = 130d,
        ViewY = 255d,
        ViewScale = 1d,
        X1 = from,
        Y1 = 0d,
        X2 = to,
        Y2 = 0d,
        X3 = from,
        Y3 = lineY,
    };

    /// <summary>The measured caption: 1.0 mm above the dimension line and 7.3819 mm of line box minus the
    /// 1.19 mm of lead above and below.</summary>
    [Fact]
    public void PlaceCaption_PutsTheCaptionAboveTheDimensionLine()
    {
        var box = TextOverlapRule.PlaceCaption(Horizontal(-19.05d, 19.05d, 70d));

        Assert.NotNull(box);
        Assert.Equal(130d + -19.05d, box!.AlongStartMm, 6);
        Assert.Equal(255d + 70d + TextOverlapRule.TextGapMm + TextOverlapRule.LineBoxPaddingMm,
            box.AcrossNearMm, 6);
        Assert.Equal(7.3819d - (2 * TextOverlapRule.LineBoxPaddingMm), box.HeightMm, 6);
    }

    /// <summary>A vertical dimension reads bottom-to-top, so its caption sits to the LEFT of the line.</summary>
    [Fact]
    public void PlaceCaption_TurnsAVerticalCaptionToTheLeft()
    {
        var input = Horizontal(0d, 0d, 0d) with
        {
            X2 = 0d,
            Y2 = 63.5d,
            X3 = -70d,
            Y3 = 25.8129d,
        };

        var box = TextOverlapRule.PlaceCaption(input);

        Assert.NotNull(box);
        Assert.Equal(1d, box!.AlongY, 6);
        Assert.Equal(0d, box.AlongX, 6);
        // The across axis points LEFT for a vertical caption, so the near edge is at x = 57.81 and the box
        // runs from there towards the dimension line at x = 60 minus the gap.
        Assert.Equal(-(60d - TextOverlapRule.TextGapMm - TextOverlapRule.LineBoxPaddingMm),
            box.AcrossNearMm, 6);
        var bounds = box.Bounds();
        Assert.Equal(60d - TextOverlapRule.TextGapMm - TextOverlapRule.LineBoxPaddingMm - box.HeightMm,
            bounds[0], 6);
        Assert.Equal(60d - TextOverlapRule.TextGapMm - TextOverlapRule.LineBoxPaddingMm, bounds[2], 6);
    }

    /// <summary>Two captions of the acceptance drawing: 4 mm apart on the sheet, so their line boxes meet.</summary>
    [Fact]
    public void Find_ReportsTwoCaptionsThatMeet()
    {
        var overlaps = TextOverlapRule.Find(new[]
        {
            TextOverlapRule.PlaceCaption(Horizontal(-19.05d, 19.05d, 70d))!,
            TextOverlapRule.PlaceCaption(Horizontal(-9.525d, 9.525d, 66d, 14.1231d, "19,05"))!,
        });

        var one = Assert.Single(overlaps);
        Assert.Equal(1d, one.DepthMm, 1);
    }

    /// <summary>The nested dimension whose extension lines cross the outer one: its TEXT is far away, so it
    /// is not an overlap. Lines are never compared.</summary>
    [Fact]
    public void Find_DoesNotReportNestedDimensionsWhoseLinesCross()
    {
        var overlaps = TextOverlapRule.Find(new[]
        {
            TextOverlapRule.PlaceCaption(Horizontal(-38.1d, 38.1d, -10d, 12.5356d, "76,2"))!,
            TextOverlapRule.PlaceCaption(Horizontal(-28.575d, 28.575d, -36d, 13.7262d, "57,15"))!,
        });

        Assert.Empty(overlaps);
    }

    /// <summary>Two captions 6 mm apart across the reading direction: their LINE BOXES would meet by
    /// 1.38 mm, their glyphs would not — so the box must be the drawn one, not the line box.</summary>
    [Fact]
    public void Find_DoesNotReportCaptionsSixMillimetresApart()
    {
        var first = Horizontal(0d, 63.5d, 25.8129d, 11.8742d, "63,5") with
        {
            X2 = 0d,
            Y2 = 63.5d,
            X3 = -70d,
        };
        var second = first with { X3 = -64d, WidthMm = 13.7262d, Label = "57,15" };

        Assert.Empty(TextOverlapRule.Find(new[]
        {
            TextOverlapRule.PlaceCaption(first)!, TextOverlapRule.PlaceCaption(second)!,
        }));
    }

    /// <summary>Touching is not an overlap: the depth must beat the tolerance before a pair is reported.</summary>
    [Fact]
    public void Find_DoesNotReportBoxesThatOnlyTouch()
    {
        var left = SheetText.FromGabarit("a", DimensionTextKind.Text, 1, new[] { 0d, 0d, 10d, 5d });
        var right = SheetText.FromGabarit("b", DimensionTextKind.Text, 1, new[] { 10d, 0d, 20d, 5d });
        var piece = SheetText.FromGabarit("c", DimensionTextKind.Text, 1,
            new[] { 9.9d, 0d, 20d, 5d });

        Assert.Empty(TextOverlapRule.Find(new[] { left, right }));
        Assert.Empty(TextOverlapRule.Find(new[] { left, piece }));
    }

    /// <summary>A text on a text is an overlap, and its depth is the shallower of the two axes.</summary>
    [Fact]
    public void Depth_OfTwoAxisAlignedBoxesIsTheShallowerAxis()
    {
        var big = SheetText.FromGabarit("А-А(1:1)", DimensionTextKind.Text, 3,
            new[] { 111.876d, 322.5d, 148.124d, 337.2637d });
        var caption = TextOverlapRule.PlaceCaption(Horizontal(-19.05d, 19.05d, 70d));

        Assert.Equal(5d, TextOverlapRule.Depth(caption!, big)!.Value, 2);
    }

    /// <summary>Rotated captions are compared on their own axes: the axis-aligned bounds of the two labels
    /// of the 30° view overlap, the boxes do not.</summary>
    [Fact]
    public void Depth_SeparatesInclinedCaptionsThatOnlyTouchInBounds()
    {
        // Two 30° captions 3 mm apart across their own normal: bounds overlap, boxes do not.
        var first = Inclined(-7.0d, 577.85d, 13.0648d, "12,51");
        var second = Inclined(-12.14d, 585.86d, 15.1815d, "27,43");

        Assert.Null(TextOverlapRule.Depth(first, second));
    }

    /// <summary>A caption whose published size was not read is NOT placed — a guess would invent overlaps.</summary>
    [Fact]
    public void PlaceCaption_ReturnsNullWithoutAPublishedSize()
    {
        Assert.Null(TextOverlapRule.PlaceCaption(Horizontal(0d, 10d, 20d, 0d)));
        Assert.Null(TextOverlapRule.PlaceCaption(Horizontal(0d, 10d, 20d) with { HeightMm = 0d }));
    }

    /// <summary>A radial caption sits on its shelf, inset 2.0 mm from the far end — the measured rule.</summary>
    [Fact]
    public void PlaceCaption_PutsARadialCaptionOnItsShelf()
    {
        var input = new DimensionTextInput
        {
            Label = "4,76",
            Kind = "diametral",
            ViewNumber = 1,
            WidthMm = 15.7106d,
            HeightMm = 7.3819d,
            ViewX = 130d,
            ViewY = 130d,
            ViewScale = 1d,
            Xc = 44.45d,
            Yc = 0d,
            Shelf0 = new[] { 199.5406d, 130d },
            Shelf1 = new[] { 176.83d, 130d },
        };

        var box = TextOverlapRule.PlaceCaption(input);

        Assert.NotNull(box);
        Assert.Equal(199.5406d - TextOverlapRule.ShelfInsetMm - 15.7106d, box!.AlongStartMm, 6);
    }

    /// <summary>A caption with no shelf sits centred above the measured centre.</summary>
    [Fact]
    public void PlaceCaption_CentresACaptionWithoutAShelf()
    {
        var input = new DimensionTextInput
        {
            Label = "88,9",
            Kind = "diametral",
            ViewNumber = 1,
            WidthMm = 15.7106d,
            HeightMm = 7.3819d,
            ViewX = 130d,
            ViewY = 130d,
            ViewScale = 1d,
            Xc = 0d,
            Yc = 0d,
        };

        var box = TextOverlapRule.PlaceCaption(input);

        Assert.NotNull(box);
        Assert.Equal(130d - (15.7106d / 2), box!.AlongStartMm, 6);
        Assert.Equal(130d + TextOverlapRule.NoShelfLeadMm, box.AcrossNearMm, 6);
    }

    /// <summary>A diametral caption turns with its published <c>Angle</c> (MEASURED on the angle probe).</summary>
    [Fact]
    public void PlaceCaption_TurnsWithTheDiametralAngle()
    {
        var box = TextOverlapRule.PlaceCaption(new DimensionTextInput
        {
            Label = "88,9",
            Kind = "diametral",
            ViewNumber = 1,
            WidthMm = 15.7106d,
            HeightMm = 7.3819d,
            ViewX = 0d,
            ViewY = 0d,
            ViewScale = 1d,
            Xc = 0d,
            Yc = 0d,
            AngleDeg = 90d,
        });

        Assert.NotNull(box);
        Assert.Equal(0d, box!.AlongX, 6);
        Assert.Equal(1d, box.AlongY, 6);
        Assert.Equal(-(15.7106d / 2), box.AlongStartMm, 6);
        Assert.Equal(TextOverlapRule.NoShelfLeadMm, box.AcrossNearMm, 6);
    }

    /// <summary>A view's scale moves everything: the same points on a 0.5 view land twice as close.</summary>
    [Fact]
    public void PlaceCaption_AppliesTheViewScale()
    {
        var box = TextOverlapRule.PlaceCaption(Horizontal(-19.05d, 19.05d, 70d) with { ViewScale = 0.5d });

        Assert.NotNull(box);
        Assert.Equal(130d + (-19.05d * 0.5d), box!.AlongStartMm, 6);
        Assert.Equal(255d + (70d * 0.5d) + TextOverlapRule.TextGapMm + TextOverlapRule.LineBoxPaddingMm,
            box.AcrossNearMm, 6);
    }

    private static SheetText Inclined(double along, double across, double length, string label)
    {
        var ux = 0.5d;
        var uy = -Math.Sqrt(3) / 2;
        return new SheetText
        {
            Label = label,
            Kind = "linear",
            ViewNumber = 5,
            AlongX = ux,
            AlongY = uy,
            AlongStartMm = along,
            AcrossNearMm = across,
            LengthMm = length,
            HeightMm = 5d,
        };
    }
}
