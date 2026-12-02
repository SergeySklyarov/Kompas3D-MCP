using KompasMcp.Domain.Bom;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The section list a refusal quotes: ordered by number, and the unread case said out loud.</summary>
/// <remarks>TEST: the list is the answer's only proof that the requested section exists in the STYLE, so a
/// style that answered nothing must not be printed as "no sections".
/// History: docs/decisions/bom.md#spec-add-row</remarks>
public class SpecificationStyleSectionsTests
{
    [Fact]
    public void SectionsAreListedByNumberWithTheirNames()
    {
        var text = SpecificationStyleSections.Describe(new Dictionary<int, string>
        {
            [25] = "Стандартные изделия",
            [20] = "Детали",
            [5] = "Документация",
        });

        Assert.Equal("5 «Документация», 20 «Детали», 25 «Стандартные изделия»", text);
    }

    [Fact]
    public void AListThatWasNotReadIsNamedAsUnread()
    {
        Assert.Equal(SpecificationStyleSections.Unread, SpecificationStyleSections.Describe(new Dictionary<int, string>()));
        Assert.Contains("не прочитан", SpecificationStyleSections.Unread, StringComparison.Ordinal);
    }
}
