using KompasMcp.Domain.Bom;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>A repeated link request must write nothing, and an unreadable name is never "the same file".</summary>
/// <remarks>MEASURED: re-writing the same name and mode marks the document changed and moves the
/// revision while <c>Update()</c> answers FALSE, so "already holds it" is decided BEFORE the write.
/// History: docs/decisions/bom.md#spec-link</remarks>
public class SpecificationLinkHoldTests
{
    private const int OnlyObjects = 0;
    private const int WithPositionCalculate = 1;

    [Theory]
    [InlineData(@"C:\Sandbox\spec.spw", @"C:\Sandbox\spec.spw")]
    [InlineData(@"C:\Sandbox\Spec.spw", @"c:\sandbox\spec.spw")]
    [InlineData(@"C:\Sandbox\..\Sandbox\spec.spw", @"C:\Sandbox\spec.spw")]
    public void TheSameFileUnderAnotherSpellingIsTheSameLink(string held, string requested) =>
        Assert.True(SpecificationLinkHold.Holds(held, OnlyObjects, requested, OnlyObjects));

    [Theory]
    [InlineData(null, @"C:\Sandbox\spec.spw", OnlyObjects, OnlyObjects)]
    [InlineData("", @"C:\Sandbox\spec.spw", OnlyObjects, OnlyObjects)]
    [InlineData("   ", @"C:\Sandbox\spec.spw", OnlyObjects, OnlyObjects)]
    [InlineData(@"C:\Sandbox\other.spw", @"C:\Sandbox\spec.spw", OnlyObjects, OnlyObjects)]
    [InlineData(@"C:\Sandbox\spec.spw", @"C:\Sandbox\spec.spw", WithPositionCalculate, OnlyObjects)]
    [InlineData(@"C:\Sandbox\spec.spw", @"C:\Sandbox\spec.spw", null, OnlyObjects)]
    public void AnUnreadOrDifferentLinkIsNotHeld(string? held, string requested, int? heldCode, int requestedCode) =>
        Assert.False(SpecificationLinkHold.Holds(held, heldCode, requested, requestedCode));

    [Theory]
    [InlineData(null, @"C:\Sandbox\spec.spw")]
    [InlineData("", @"C:\Sandbox\spec.spw")]
    [InlineData("bad\0name.spw", @"C:\Sandbox\spec.spw")]
    public void AMalformedOrEmptyNameIsNotTheSameFile(string? first, string second) =>
        Assert.False(SpecificationLinkHold.SameFile(first, second));
}
