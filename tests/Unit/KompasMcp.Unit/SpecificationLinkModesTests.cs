using KompasMcp.Domain.Bom;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The link modes <c>kompas_link_specification</c> offers, and the default of an omitted field.</summary>
/// <remarks>DOC: <c>ispecificationtuning_linktype.html</c> names exactly three modes; a fourth name would
/// be refused by the adapter, so the vocabulary is held here in one place.
/// History: docs/decisions/bom.md#spec-link</remarks>
public class SpecificationLinkModesTests
{
    [Fact]
    public void TheVocabularyIsTheThreeDocumentedModes()
    {
        Assert.Equal(new[] { "none", "only_objects", "with_position_calculate" },
            SpecificationLinkModes.All);
        Assert.True(SpecificationLinkModes.IsDeclared(SpecificationLinkModes.None));
        Assert.True(SpecificationLinkModes.IsDeclared(SpecificationLinkModes.OnlyObjects));
        Assert.True(SpecificationLinkModes.IsDeclared(SpecificationLinkModes.WithPositionCalculate));
        Assert.False(SpecificationLinkModes.IsDeclared("always"));
        Assert.False(SpecificationLinkModes.IsDeclared(null));
    }

    [Theory]
    [InlineData(null, "only_objects")]
    [InlineData("", "only_objects")]
    [InlineData("   ", "only_objects")]
    [InlineData("none", "none")]
    [InlineData(" with_position_calculate ", "with_position_calculate")]
    public void AnOmittedModeMeansTheLinkIsOnAndTrimsTheGivenOne(string? given, string expected) =>
        Assert.Equal(expected, SpecificationLinkModes.Resolve(given));

    [Fact]
    public void TheDefaultIsAConnectedLink()
    {
        // A default of "none" would connect the documents and transmit nothing — the least useful reading
        // of an omitted field, so the default is named by a test rather than left to a comment.
        Assert.NotEqual(SpecificationLinkModes.None, SpecificationLinkModes.Default);
        Assert.Equal(SpecificationLinkModes.OnlyObjects, SpecificationLinkModes.Default);
    }
}
