using KompasMcp.Contracts;
using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The sheet-format vocabulary and the smallest-format hint: the words the tools accept, the
/// refusals that name the allowed values, and which standard sheet holds an image.</summary>
/// <remarks>TEST: only numbers and words go in, so every branch is exercised without КОМПАС. The measured
/// sides and insets below are the ones the probe took from the running kernel (A4 portrait reads
/// 210×297 with the free place inside the frames x[20..205] y[60..278]).
/// History: docs/decisions/drawings.md#sheet-format</remarks>
public class SheetFormatRuleTests
{
    /// <summary>The A4 portrait sheet as the kernel reported it: sides and the free place inside frames.</summary>
    private static readonly double[] A4PortraitFrame = { 20d, 278d, 205d, 60d };

    private static readonly double[] A4LandscapeFrame = { 20d, 191d, 292d, 60d };

    [Theory]
    [InlineData("a0")]
    [InlineData("a1")]
    [InlineData("a2")]
    [InlineData("a3")]
    [InlineData("a4")]
    [InlineData("a5")]
    public void Validate_AcceptsEveryStandardFormat(string format)
    {
        var verdict = SheetFormatRule.Validate(format, null, null, null, null, formatRequired: true);
        Assert.Null(verdict.Refusal);
        Assert.Equal(format, verdict.Request?.Format);
    }

    /// <summary>The user format is accepted with its two sides, and only with them.</summary>
    [Fact]
    public void Validate_AcceptsTheUserFormatWithBothSides()
    {
        var verdict = SheetFormatRule.Validate("user", null, null, 400d, 300d, formatRequired: true);
        Assert.Null(verdict.Refusal);
        Assert.True(verdict.Request?.IsUser);
        Assert.Equal(400d, verdict.Request?.WidthMm);
    }

    /// <summary>The wire words are the client's spelling, not a case convention of the server's own.</summary>
    [Fact]
    public void Validate_AcceptsACapitalisedWord()
    {
        var verdict = SheetFormatRule.Validate(" A2 ", "Landscape", 2, null, null, formatRequired: true);
        Assert.Null(verdict.Refusal);
        Assert.Equal("a2", verdict.Request?.Format);
        Assert.Equal("landscape", verdict.Request?.Orientation);
        Assert.Equal(2, verdict.Request?.Multiplicity);
    }

    [Fact]
    public void Validate_RefusesAnUnknownFormat_NamingTheAllowedOnes()
    {
        var verdict = SheetFormatRule.Validate("a7", null, null, null, null, formatRequired: true);
        Assert.NotNull(verdict.Refusal);
        Assert.Equal("sheet_format", verdict.Field);
        Assert.Equal(SheetFormatRule.Formats, verdict.Allowed);
        Assert.Contains("a0", verdict.Refusal, StringComparison.Ordinal);
        Assert.Contains("user", verdict.Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_RefusesAnUnknownOrientation_NamingBothDocumentedOnes()
    {
        var verdict = SheetFormatRule.Validate("a3", "diagonal", null, null, null, formatRequired: true);
        Assert.Equal("sheet_orientation", verdict.Field);
        Assert.Equal(SheetFormatRule.Orientations, verdict.Allowed);
    }

    /// <summary>Multiplicity is «кратность», a count of standard sheets: zero and negatives are not a sheet.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Validate_RefusesANonPositiveMultiplicity(int multiplicity)
    {
        var verdict = SheetFormatRule.Validate("a4", null, multiplicity, null, null, formatRequired: true);
        Assert.Equal("sheet_multiplicity", verdict.Field);
        Assert.NotNull(verdict.Refusal);
    }

    [Fact]
    public void Validate_RefusesAUserFormatWithoutBothSides()
    {
        var verdict = SheetFormatRule.Validate("user", null, null, 400d, null, formatRequired: true);
        Assert.Equal("sheet_height_mm", verdict.Field);
    }

    /// <summary>DOC: orientation and multiplicity are «только для стандартных форматов».</summary>
    [Fact]
    public void Validate_RefusesOrientationOnAUserFormat()
    {
        var verdict = SheetFormatRule.Validate("user", "portrait", null, 400d, 300d, formatRequired: true);
        Assert.Equal("sheet_orientation", verdict.Field);
    }

    /// <summary>DOC: width and height are «только для пользовательских форматов».</summary>
    [Fact]
    public void Validate_RefusesSidesOnAStandardFormat()
    {
        var verdict = SheetFormatRule.Validate("a2", null, null, 500d, 400d, formatRequired: true);
        Assert.Equal("sheet_width_mm", verdict.Field);
    }

    /// <summary>The other sheet fields belong to a FORMAT: alone they would change a sheet nobody named.</summary>
    [Fact]
    public void Validate_RefusesMultiplicityWithoutAFormat()
    {
        var verdict = SheetFormatRule.Validate(null, null, 2, null, null, formatRequired: false);
        Assert.Equal("sheet_format", verdict.Field);
    }

    [Fact]
    public void Validate_ReturnsNoRequestWhenNothingWasAsked()
    {
        var verdict = SheetFormatRule.Validate(null, null, null, null, null, formatRequired: false);
        Assert.Null(verdict.Refusal);
        Assert.Null(verdict.Request);
    }

    /// <summary>The setter's whole purpose is the format, so it does not accept «ничего не просили».</summary>
    [Fact]
    public void Validate_RequiresTheFormatWhenTheToolTakesNothingElse()
    {
        var verdict = SheetFormatRule.Validate(null, null, null, null, null, formatRequired: true);
        Assert.Equal("sheet_format", verdict.Field);
    }

    [Fact]
    public void NominalMm_PutsTheLongSideFirstOnlyInLandscape()
    {
        Assert.Equal((210d, 297d), SheetFormatRule.NominalMm("a4", "portrait"));
        Assert.Equal((297d, 210d), SheetFormatRule.NominalMm("a4", "landscape"));
        Assert.Equal((594d, 420d), SheetFormatRule.NominalMm("a2", "landscape"));
        Assert.Null(SheetFormatRule.NominalMm("user", "portrait"));
    }

    /// <summary>A view outside the frames because of its POSITION is moved, not given a bigger sheet.</summary>
    [Fact]
    public void FitsUsableArea_ComparesTheImageSize_NotItsPosition()
    {
        Assert.True(SheetFormatRule.FitsUsableArea(new[] { -300d, 20d, -250d, 120d }, A4PortraitFrame));
        Assert.False(SheetFormatRule.FitsUsableArea(new[] { 0d, 300d, 400d, 20d }, A4PortraitFrame));
        Assert.Null(SheetFormatRule.FitsUsableArea(new[] { 0d, 300d }, A4PortraitFrame));
    }

    /// <summary>A4 portrait's free place is 185×218 mm, so a 320×240 image needs the next size up.</summary>
    [Fact]
    public void SmallestFitting_NamesTheSmallestFormatThatHoldsTheImage()
    {
        var image = new[] { 0d, 240d, 320d, 0d };

        Assert.False(SheetFormatRule.FitsUsableArea(image, A4PortraitFrame));
        var fit = SheetFormatRule.SmallestFitting(image, A4PortraitFrame, 210d, 297d, "portrait");
        Assert.Equal("a2", fit?.Format);
        Assert.Equal("portrait", fit?.Orientation);
    }

    /// <summary>Same image on a landscape sheet: A3 in landscape holds it, and the current orientation is
    /// tried first, so A3 portrait (272 mm wide) is rejected before A3 landscape (395×218) is chosen.</summary>
    [Fact]
    public void SmallestFitting_PrefersTheCurrentOrientation_ThenTheOther()
    {
        var image = new[] { 0d, 200d, 300d, 0d };

        var landscape = SheetFormatRule.SmallestFitting(image, A4LandscapeFrame, 297d, 210d, "landscape");
        Assert.Equal("a3", landscape?.Format);
        Assert.Equal("landscape", landscape?.Orientation);
    }

    /// <summary>An image taller than A0 in one direction is not «A0»: nothing standard holds it.</summary>
    [Fact]
    public void SmallestFitting_ReturnsNullWhenNoStandardFormatHoldsTheImage()
    {
        var image = new[] { 0d, 2000d, 2000d, 0d };
        Assert.Null(SheetFormatRule.SmallestFitting(image, A4PortraitFrame, 210d, 297d, "portrait"));
    }

    /// <summary>A hole in the readings is a named gap: no format is suggested from half the numbers.</summary>
    [Fact]
    public void SmallestFitting_ReturnsNullWhenTheSizeWasNotRead()
    {
        Assert.Null(SheetFormatRule.SmallestFitting(null, A4PortraitFrame, 210d, 297d, "portrait"));
        Assert.Null(SheetFormatRule.SmallestFitting(new[] { 0d, 100d, 100d, 0d }, null, 210d, 297d, "portrait"));
        Assert.Null(SheetFormatRule.SmallestFitting(new[] { 0d, 100d, 100d, 0d }, A4PortraitFrame, 0d, 0d, "portrait"));
    }

    /// <summary>The hint is worded in the client's language: the format name and the orientation.</summary>
    [Fact]
    public void Describe_NamesTheFormatAndTheOrientation()
    {
        Assert.Equal("A2, альбомная", SheetFormatRule.Describe("a2", "landscape"));
        Assert.Equal("A4, книжная", SheetFormatRule.Describe("a4", "portrait"));
        Assert.Equal("формат не прочитан, книжная", SheetFormatRule.Describe(null, "portrait"));
    }

    /// <summary>The tool catalog publishes exactly the words the rule accepts, so a client can read the
    /// vocabulary from the schema instead of guessing it.</summary>
    [Fact]
    public void CatalogSchema_PublishesTheSameFormatWords()
    {
        var tool = KompasMcp.Host.Catalog.ToolCatalog.All
            .Single(item => item.Name == "kompas_set_sheet_format");
        var published = tool.InputSchema["properties"]?["sheet_format"]?["enum"]?.AsArray()
            .Select(node => node?.GetValue<string>() ?? string.Empty)
            .ToList();
        Assert.NotNull(published);
        Assert.Equal(SheetFormatRule.Formats, published);
    }
}
